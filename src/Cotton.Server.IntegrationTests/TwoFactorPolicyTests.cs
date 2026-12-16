// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Models;
using Cotton.Server.Auth;
using Microsoft.AspNetCore.Http;
using OtpNet;
using System.Net.Http.Headers;

namespace Cotton.Server.IntegrationTests
{
    public class TwoFactorPolicyTests : AuthEndpointTestBase
    {
        private const string Auth = "/api/v1/auth/";
        private const string Factor = Auth + "login/factor";
        private const string Policy = "/api/v1/settings/authentication-policy/require-two-factor";
        private const string MemberPassword = "UserPass_123";

        [Test]
        public async Task UpdatePolicy_RequiresExplicitEnabledValue()
        {
            UseSession(await LoginAsync("admin", "testpassword"));
            await EnrollAdminAsync();
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            SettingsProvider settings = scope.ServiceProvider.GetRequiredService<SettingsProvider>();
            await settings.UpdateSettingsAsync(current => current.AuthenticationPolicy = AuthenticationPolicy.RequireTwoFactor, "http://localhost");

            using HttpResponseMessage empty = await _client.PatchAsJsonAsync(Policy, new { });
            using HttpResponseMessage partial = await _client.PatchAsJsonAsync(Policy, new { exemptOpenIdFromTwoFactor = true });
            Assert.That(empty.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(partial.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(settings.GetServerSettings().AuthenticationPolicy, Is.EqualTo(AuthenticationPolicy.RequireTwoFactor));

            using HttpResponseMessage disable = await _client.PatchAsJsonAsync(Policy, new { enabled = false });
            disable.EnsureSuccessStatusCode();
            Assert.That(settings.GetServerSettings().AuthenticationPolicy, Is.EqualTo(AuthenticationPolicy.Optional));
        }

        [TestCase(UserRole.User, false)]
        [TestCase(UserRole.User, true)]
        [TestCase(UserRole.Admin, false)]
        [TestCase(UserRole.Admin, true)]
        public async Task Enable_ExistingSessionCanEnroll_NewSignInMustProveItsOwnFactor(UserRole role, bool passkey)
        {
            AuthSessionResponseDto admin = await LoginAsync("admin", "testpassword");
            UseSession(admin);
            using HttpResponseMessage created = await _client!.PostAsJsonAsync("/api/v1/users",
                new { username = "member", email = "member@example.test", password = MemberPassword, role });
            created.EnsureSuccessStatusCode();
            AuthSessionResponseDto old = await LoginAsync("member", MemberPassword);
            UseSession(admin);
            string otp = await EnrollAdminAsync();
            using HttpResponseMessage strong = await _client.PostAsJsonAsync(Auth + "login",
                new { username = "admin", password = "testpassword", twoFactorCode = otp });
            strong.EnsureSuccessStatusCode();
            UseSession((await strong.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!);
            using HttpResponseMessage enable = await _client.PatchAsJsonAsync(Policy,
                new { enabled = true, exemptOpenIdFromTwoFactor = false });
            enable.EnsureSuccessStatusCode();
            UseSession(old);
            using HttpResponseMessage gated = await _client.GetAsync(Auth + "sessions");
            Assert.That(gated.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await gated.Content.ReadAsStringAsync(), Does.Contain("mfa_setup_required"));
            using HttpResponseMessage refresh = await _client.PostAsync(Auth + "refresh?refreshToken=" + Uri.EscapeDataString(old.RefreshToken!), null);
            refresh.EnsureSuccessStatusCode();

            _client.DefaultRequestHeaders.Authorization = null;
            using HttpResponseMessage challenge = await _client.PostAsJsonAsync(Auth + "login", new { username = "member", password = MemberPassword });
            Assert.That(challenge.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await challenge.Content.ReadAsStringAsync(), Does.Contain("sign_in_factor_required"));
            string cookie = challenge.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
            _client.DefaultRequestHeaders.Add("Cookie", cookie);
            SignInFactorsDto factors = (await _client.GetFromJsonAsync<SignInFactorsDto>(Factor))!;
            Assert.That(factors.HasTotp || factors.HasPasskey, Is.False);
            using HttpResponseMessage completed = passkey ? await RegisterKeyAsync() : await RegisterTotpAsync();
            completed.EnsureSuccessStatusCode();
            AuthSessionResponseDto result = (await completed.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!;
            Assert.That(result.User.Id, Is.EqualTo(old.User.Id));
            Assert.That(result.RecoveryCodes, Has.Length.EqualTo(10));
            _client.DefaultRequestHeaders.Remove("Cookie");
            UseSession(old);
            using HttpResponseMessage allowed = await _client.GetAsync(Auth + "sessions");
            allowed.EnsureSuccessStatusCode();
            using HttpResponseMessage weakEnrollment = await _client!.PostAsync(Auth + "totp/setup", null);
            Assert.That(weakEnrollment.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            UseSession(admin);
            using HttpResponseMessage diagnostic = await _client.GetAsync("/api/v1/server/security/status");
            diagnostic.EnsureSuccessStatusCode();
        }

        [TestCase(AuthenticationPolicy.Optional, false, false)]
        [TestCase(AuthenticationPolicy.RequireTwoFactor, true, true)]
        [TestCase(AuthenticationPolicy.RequireTwoFactorExceptOpenId, false, true)]
        public async Task OpenIdExemption_AppliesAtSignInAndToExistingSessions(AuthenticationPolicy policy,
            bool openIdRequiresFactor, bool passwordRequiresFactor)
        {
            AuthSessionResponseDto admin = await LoginAsync("admin", "testpassword");
            UseSession(admin);
            using HttpResponseMessage created = await _client!.PostAsJsonAsync("/api/v1/users",
                new { username = "member", email = "member@example.test", password = MemberPassword, role = UserRole.User });
            created.EnsureSuccessStatusCode();
            AuthSessionResponseDto password = await LoginAsync("member", MemberPassword);
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            SettingsProvider settings = scope.ServiceProvider.GetRequiredService<SettingsProvider>();
            await settings.UpdateSettingsAsync(current => current.AuthenticationPolicy = policy, "http://localhost");
            CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            User member = await db.Users.SingleAsync(user => user.Id == password.User.Id);
            IHttpContextAccessor accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            accessor.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            accessor.HttpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
            SignInFactorChallenge challenge = scope.ServiceProvider.GetRequiredService<SignInFactorChallenge>();
            Assert.That(challenge.BeginIfRequired(member, AuthType.OpenIdConnect, false, "/"), Is.EqualTo(openIdRequiresFactor));
            Assert.That(challenge.BeginIfRequired(member, AuthType.Credentials, false, "/"), Is.EqualTo(passwordRequiresFactor));
            Assert.That(challenge.BeginIfRequired(member, AuthType.OpenIdConnect, false, "/login/recover"), Is.True);
            AuthSessionIssuer issuer = scope.ServiceProvider.GetRequiredService<AuthSessionIssuer>();
            AuthSessionResponseDto oidc = await issuer.SignInAsync(member, false, AuthType.OpenIdConnect);
            accessor.HttpContext = null;

            UseSession(password);
            using HttpResponseMessage passwordStatus = await _client.GetAsync(Auth + "factor-status");
            Assert.That(passwordStatus.StatusCode, Is.EqualTo(passwordRequiresFactor ? HttpStatusCode.Forbidden : HttpStatusCode.NoContent));
            UseSession(oidc);
            using HttpResponseMessage oidcStatus = await _client.GetAsync(Auth + "factor-status");
            Assert.That(oidcStatus.StatusCode, Is.EqualTo(openIdRequiresFactor ? HttpStatusCode.Forbidden : HttpStatusCode.NoContent));
        }

        private async Task<string> EnrollAdminAsync()
        {
            using HttpResponseMessage setup = await _client!.PostAsync(Auth + "totp/setup", null);
            setup.EnsureSuccessStatusCode();
            string secret = (await setup.Content.ReadFromJsonAsync<TotpSetup>())!.SecretBase32;
            string otp = new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp();
            using HttpResponseMessage confirm = await _client.PostAsJsonAsync(Auth + "totp/confirm", new { twoFactorCode = otp });
            confirm.EnsureSuccessStatusCode();
            return otp;
        }

        private void UseSession(AuthSessionResponseDto session) =>
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        private async Task<HttpResponseMessage> RegisterKeyAsync()
        {
            using PasskeyTestAuthenticator authenticator = new();
            using HttpResponseMessage options = await _client!.PostAsync(Factor + "/passkey/setup", null);
            options.EnsureSuccessStatusCode();
            PasskeyRegistrationOptionsResponseDto start = (await options.Content.ReadFromJsonAsync<PasskeyRegistrationOptionsResponseDto>())!;
            return await _client.PostAsJsonAsync(Factor + "/passkey/register", new { start.RequestId, credential = authenticator.Register(start.Options) });
        }

        private async Task<HttpResponseMessage> RegisterTotpAsync()
        {
            using HttpResponseMessage options = await _client!.PostAsync(Factor + "/totp/setup", null);
            options.EnsureSuccessStatusCode();
            TotpSetup setup = (await options.Content.ReadFromJsonAsync<TotpSetup>())!;
            Totp totp = new(Base32Encoding.ToBytes(setup.SecretBase32));
            return await _client.PostAsJsonAsync(Factor + "/totp/verify", new { twoFactorCode = totp.ComputeTotp() });
        }
    }
}
