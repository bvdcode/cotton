// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Auth;
using Cotton.Server.Models;
using Cotton.Server.Models.Requests;
using Microsoft.EntityFrameworkCore.Migrations;
using OtpNet;
using System.Net.Http.Headers;
using CottonLoginRequestDto = Cotton.Auth.LoginRequestDto;

namespace Cotton.Server.IntegrationTests
{
    public class AuthenticationPolicyTests : AuthEndpointTestBase
    {
        private const string Route = "/api/v1/settings/authentication-policy";

        [Test]
        public async Task RequiringTwoFactors_ProtectsSignInAndExistingSessions()
        {
            AuthSessionResponseDto original = await LoginAsync("testuser", "testpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", original.AccessToken);
            using HttpResponseMessage unprepared = await _client.PatchAsJsonAsync(Route, AuthenticationPolicy.RequireTwoFactor);
            Assert.That(unprepared.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            JsonElement enrollmentProblem = await unprepared.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(enrollmentProblem.GetProperty("code").GetString(), Is.EqualTo("mfa_enrollment_required"));
            Assert.That(enrollmentProblem.TryGetProperty("errors", out _), Is.False);

            using HttpResponseMessage setup = await _client.PostAsync("/api/v1/auth/totp/setup", null);
            setup.EnsureSuccessStatusCode();
            TotpSetup factor = (await setup.Content.ReadFromJsonAsync<TotpSetup>())!;
            Totp authenticator = new(Base32Encoding.ToBytes(factor.SecretBase32));
            using HttpResponseMessage confirm = await _client.PostAsJsonAsync("/api/v1/auth/totp/confirm",
                new ConfirmTotpRequestDto { TwoFactorCode = authenticator.ComputeTotp() });
            confirm.EnsureSuccessStatusCode();

            using HttpResponseMessage enabled = await _client.PatchAsJsonAsync(Route, AuthenticationPolicy.RequireTwoFactor);
            Assert.That(enabled.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            using HttpResponseMessage previousSession = await _client.GetAsync(Route);
            Assert.That(previousSession.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            _client.DefaultRequestHeaders.Authorization = null;
            using HttpResponseMessage passwordOnly = await PostLoginAsync("testuser", "testpassword", "8.8.8.8");
            Assert.That(passwordOnly.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            using HttpRequestMessage loginRequest = new(HttpMethod.Post, "/api/v1/auth/login")
            {
                Content = JsonContent.Create(new CottonLoginRequestDto
                {
                    Username = "testuser",
                    Password = "testpassword",
                    TwoFactorCode = authenticator.ComputeTotp(),
                }),
            };
            loginRequest.Headers.Add("X-Forwarded-For", "8.8.8.8");
            using HttpResponseMessage login = await _client.SendAsync(loginRequest);
            login.EnsureSuccessStatusCode();
            AuthSessionResponseDto current = (await login.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!;
            _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", current.AccessToken);
            using HttpResponseMessage currentSession = await _client.GetAsync(Route);
            Assert.That(currentSession.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        [Test]
        public async Task MigratingExistingSettings_PreservesSettingsAndDefaultsToOptionalPolicy()
        {
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            SettingsProvider settings = scope.ServiceProvider.GetRequiredService<SettingsProvider>();
            CottonServerSettings original = await settings.EnsureServerSettingsAsync("https://cotton.example");
            database.ChangeTracker.Clear();
            await database.GetService<IMigrator>().MigrateAsync("20261115223211_AllowExpiredShareTokenReuse");
            await database.Database.MigrateAsync();

            CottonServerSettings upgraded = await database.ServerSettings.SingleAsync();
            Assert.Multiple(() =>
            {
                Assert.That(upgraded.Id, Is.EqualTo(original.Id));
                Assert.That(upgraded.InstanceId, Is.EqualTo(original.InstanceId));
                Assert.That(upgraded.PublicBaseUrl, Is.EqualTo(original.PublicBaseUrl));
                Assert.That(upgraded.AuthenticationPolicy, Is.EqualTo(AuthenticationPolicy.Optional));
                Assert.That(database.Entry(upgraded).Metadata.FindProperty(DatabaseIntegrityColumns.MacProperty), Is.Null);
                Assert.That(database.Entry(upgraded).Metadata.FindProperty(DatabaseIntegrityColumns.VersionProperty), Is.Null);
            });
            Assert.That(await scope.ServiceProvider.GetRequiredService<InstanceAuthenticationPolicy>()
                .GetAsync(CancellationToken.None), Is.EqualTo(AuthenticationPolicy.Optional));
        }

        [Test]
        public async Task PasskeyIntegrity_OldSignaturesVerifyWithoutGrantingHardwareStatus()
        {
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            IDatabaseIntegrityProtector protector = scope.ServiceProvider.GetRequiredService<IDatabaseIntegrityProtector>();
            UserPasskeyCredentialIntegrityDescriptor descriptor = new();
            UserPasskeyCredential credential = new()
            {
                UserId = Guid.NewGuid(),
                CredentialId = [1],
                PublicKey = [2],
                UserHandle = [3],
            };
            IDatabaseIntegrityDescriptor versionOne = descriptor.ForVersion(1);
            DatabaseIntegrityKeyProvider keyProvider = scope.ServiceProvider.GetRequiredService<DatabaseIntegrityKeyProvider>();
            using HMACSHA256 hmac = keyProvider.CreateHmac();
            byte[] legacySignature = hmac.ComputeHash(versionOne.BuildCanonicalPayload(credential));
            Assert.That(protector.Verify(credential, versionOne, legacySignature), Is.True);

            credential.HardwareAttestationVerified = true;
            Assert.That(protector.Verify(credential, versionOne, legacySignature), Is.False);
            byte[] currentSignature = protector.Sign(credential, descriptor);
            Assert.That(protector.Verify(credential, descriptor, currentSignature), Is.True);
            credential.HardwareAttestationVerified = false;
            Assert.That(protector.Verify(credential, descriptor, currentSignature), Is.False);
        }
    }
}
