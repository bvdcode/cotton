// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.Net.Http.Headers;
using Cotton.Server.Models;
using Cotton.Server.Models.Requests;
using OtpNet;

namespace Cotton.Server.IntegrationTests
{
    public class AuthTotpTests : AuthEndpointTestBase
    {
        [Test]
        public async Task Totp_SetupIsBoundToTheSessionUntilConfirmation()
        {
            AuthSessionResponseDto first = await LoginAsync("totpuser", "testpassword");
            AuthSessionResponseDto second = await LoginAsync("totpuser", "testpassword");
            HttpClient client = _client!;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", first.AccessToken);
            using HttpResponseMessage start = await client.PostAsync("/api/v1/auth/totp/setup", null);
            start.EnsureSuccessStatusCode();
            TotpSetup setup = (await start.Content.ReadFromJsonAsync<TotpSetup>())!;
            Totp factor = new(Base32Encoding.ToBytes(setup.SecretBase32));

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", second.AccessToken);
            using HttpResponseMessage other = await client.PostAsJsonAsync("/api/v1/auth/totp/confirm",
                new ConfirmTotpRequestDto { TwoFactorCode = factor.ComputeTotp() });
            Assert.That(other.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            using HttpResponseMessage another = await client.PostAsync("/api/v1/auth/totp/setup", null);
            another.EnsureSuccessStatusCode();
            Assert.That((await another.Content.ReadFromJsonAsync<TotpSetup>())!.SecretBase32, Is.Not.EqualTo(setup.SecretBase32));

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", first.AccessToken);
            using HttpResponseMessage repeated = await client.PostAsync("/api/v1/auth/totp/setup", null);
            repeated.EnsureSuccessStatusCode();
            Assert.That((await repeated.Content.ReadFromJsonAsync<TotpSetup>())!.SecretBase32, Is.EqualTo(setup.SecretBase32));
            using HttpResponseMessage completed = await client.PostAsJsonAsync("/api/v1/auth/totp/confirm",
                new ConfirmTotpRequestDto { TwoFactorCode = factor.ComputeTotp() });
            completed.EnsureSuccessStatusCode();
            Assert.That(await completed.Content.ReadFromJsonAsync<string[]>(), Has.Length.EqualTo(10));
        }

        [Test]
        public async Task Totp_DisablingDoesNotReactivateAnotherSessionsPendingSetup()
        {
            AuthSessionResponseDto first = await LoginAsync("totpuser", "testpassword");
            AuthSessionResponseDto second = await LoginAsync("totpuser", "testpassword");
            HttpClient client = _client!;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", first.AccessToken);
            using HttpResponseMessage start = await client.PostAsync("/api/v1/auth/totp/setup", null);
            start.EnsureSuccessStatusCode();
            TotpSetup pending = (await start.Content.ReadFromJsonAsync<TotpSetup>())!;
            Totp stale = new(Base32Encoding.ToBytes(pending.SecretBase32));

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", second.AccessToken);
            Totp active = await SetupAndConfirmTotpAsync();
            await DisableWithProofAsync(active);

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", first.AccessToken);
            using HttpResponseMessage confirm = await client.PostAsJsonAsync("/api/v1/auth/totp/confirm",
                new ConfirmTotpRequestDto { TwoFactorCode = stale.ComputeTotp() });
            Assert.That(confirm.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            await SetupAndConfirmTotpAsync();
        }

        [Test]
        public async Task Totp_Setup_Confirm_And_Disable_Reset_Failed_Attempts()
        {
            Assert.That(_client, Is.Not.Null);

            AuthSessionResponseDto login = await LoginAsync("totpuser", "testpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);

            Totp factor = await SetupAndConfirmTotpAsync();
            await DisableWithProofAsync(factor);
            Assert.That(await GetTotpFailedAttemptsAsync("totpuser"), Is.Zero);

            await SetTotpFailedAttemptsAsync("totpuser", 1);
            await SetupAndConfirmTotpAsync();
            Assert.That(await GetTotpFailedAttemptsAsync("totpuser"), Is.Zero);
        }

        private async Task DisableWithProofAsync(Totp factor)
        {
            HttpClient client = _client!;
            using HttpResponseMessage proof = await client.PostAsJsonAsync("/api/v1/auth/login", new
            {
                username = "totpuser", password = "testpassword", twoFactorCode = factor.ComputeTotp()
            });
            proof.EnsureSuccessStatusCode();
            AuthSessionResponseDto verified = (await proof.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", verified.AccessToken);

            await SetTotpFailedAttemptsAsync("totpuser", 1);
            using HttpRequestMessage disableRequest = new(HttpMethod.Delete, "/api/v1/auth/totp/disable")
            {
                Content = JsonContent.Create(new DisableTotpRequestDto { Password = "testpassword" }),
            };
            using HttpResponseMessage disableResponse = await client.SendAsync(disableRequest);
            Assert.That(disableResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        private async Task<Totp> SetupAndConfirmTotpAsync()
        {
            using HttpResponseMessage setupResponse = await _client!.PostAsync(
                "/api/v1/auth/totp/setup",
                content: null);
            TotpSetup? setup = await setupResponse.Content.ReadFromJsonAsync<TotpSetup>();
            Assert.Multiple(() =>
            {
                Assert.That(setupResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(setup, Is.Not.Null);
                Assert.That(
                    setup?.OtpAuthUri,
                    Does.StartWith("otpauth://totp/cotton:totpuser%40localhost?"));
                Assert.That(
                    setup?.OtpAuthUri,
                    Does.Contain("&imagelink=http%3A%2F%2Flocalhost%2Fassets%2Ficons%2Ficon-192.png"));
            });

            Totp totp = new(Base32Encoding.ToBytes(setup!.SecretBase32));
            using HttpResponseMessage confirmResponse = await _client.PostAsJsonAsync(
                "/api/v1/auth/totp/confirm",
                new ConfirmTotpRequestDto { TwoFactorCode = totp.ComputeTotp() });
            Assert.That(confirmResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            return totp;
        }

        private async Task SetTotpFailedAttemptsAsync(string username, int failedAttempts)
        {
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            CottonDbContext dbContext = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            User user = await dbContext.Users.SingleAsync(user => user.Username == username);
            user.TotpFailedAttempts = failedAttempts;
            await dbContext.SaveChangesAsync();
        }
    }
}
