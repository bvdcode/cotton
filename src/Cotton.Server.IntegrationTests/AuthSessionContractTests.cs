// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using EasyExtensions.Models.Enums;
using System.Net.Http.Headers;
using Cotton.Server.Models;
using Cotton.Server.Models.Requests;
using OtpNet;

namespace Cotton.Server.IntegrationTests
{
    public class AuthSessionContractTests : AuthEndpointTestBase
    {
        [Test]
        public async Task Login_InvalidPassword_PreservesProblemDetailsContract()
        {
            await LoginAsync("testuser", "testpassword");
            using HttpResponseMessage response = await PostLoginAsync("testuser", "wrong-password", "8.8.8.8");
            await AssertProblemAsync(response, HttpStatusCode.Unauthorized,
                "Invalid username or password", "unauthorized", "/api/v1/auth/login");
        }

        [Test]
        public async Task Refresh_MissingOrRevokedToken_PreservesProblemDetailsContract()
        {
            using HttpResponseMessage missing = await _client!.PostAsync("/api/v1/auth/refresh", null);
            await AssertProblemAsync(missing, HttpStatusCode.NotFound,
                "Refresh token was not provided.", "not_found", "/api/v1/auth/refresh");

            AuthSessionResponseDto login = await LoginAsync("testuser", "testpassword");
            using HttpResponseMessage refresh = await _client.PostAsync(
                $"/api/v1/auth/refresh?refreshToken={Uri.EscapeDataString(login.RefreshToken)}", null);
            refresh.EnsureSuccessStatusCode();
            AuthSessionResponseDto? renewed = await refresh.Content.ReadFromJsonAsync<AuthSessionResponseDto>();
            Assert.That(renewed?.RefreshToken, Is.Not.Null.And.Not.EqualTo(login.RefreshToken));
            Assert.That(ReadAuthenticationMethod(login), Is.EqualTo(AuthType.Credentials.ToString()));
            Assert.That(ReadAuthenticationMethod(renewed!), Is.EqualTo(ReadAuthenticationMethod(login)));

            using HttpResponseMessage replay = await _client.PostAsync(
                $"/api/v1/auth/refresh?refreshToken={Uri.EscapeDataString(login.RefreshToken)}", null);
            await AssertProblemAsync(replay, HttpStatusCode.NotFound,
                "Refresh token not found or revoked.", "not_found", "/api/v1/auth/refresh");
        }

        [Test]
        public async Task Logout_UsesCookie_RevokesAccessAndClearsBothCookies()
        {
            AuthSessionResponseDto login = await LoginAsync("testuser", "testpassword");
            using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/auth/logout");
            request.Headers.Add("Cookie", $"refresh_token={login.RefreshToken}");
            using HttpResponseMessage response = await _client!.SendAsync(request);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            string[] cookies = response.Headers.GetValues("Set-Cookie").ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(cookies.Any(cookie => cookie.StartsWith("refresh_token=;", StringComparison.Ordinal)), Is.True);
                Assert.That(cookies.Any(cookie => cookie.StartsWith("access_token=;", StringComparison.Ordinal)), Is.True);
            });

            _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
            using HttpResponseMessage me = await _client.GetAsync("/api/v1/auth/me");
            Assert.That(me.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        }

        [Test]
        public async Task Login_WithTotp_PreservesFailuresAndResetsCounterOnSuccess()
        {
            AuthSessionResponseDto login = await LoginAsync("totpuser", "testpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
            Totp totp = await SetUpTotpAsync();
            _client.DefaultRequestHeaders.Authorization = null;

            using HttpResponseMessage missing = await PostLoginAsync("totpuser", "testpassword", "8.8.8.8");
            await AssertProblemAsync(missing, HttpStatusCode.Forbidden,
                "Two-factor authentication code is required", "totp_required", "/api/v1/auth/login");

            using HttpResponseMessage invalid = await PostTotpLoginAsync("invalid");
            await AssertProblemAsync(invalid, HttpStatusCode.Forbidden,
                "Invalid two-factor authentication code", "invalid_totp", "/api/v1/auth/login");
            Assert.That(await GetTotpFailedAttemptsAsync("totpuser"), Is.EqualTo(1));

            using HttpResponseMessage valid = await PostTotpLoginAsync(totp.ComputeTotp());
            Assert.That(valid.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            AuthSessionResponseDto signedIn = (await valid.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!;
            Assert.That(ReadAuthenticationMethod(signedIn), Is.EqualTo(AuthType.TimeBasedOneTimePassword.ToString()));
            Assert.That(await GetTotpFailedAttemptsAsync("totpuser"), Is.Zero);
        }

        [Test]
        public async Task PendingSignIn_DistinguishesIncorrectCodesFromLockout()
        {
            const string verify = "/api/v1/auth/login/factor/totp/verify";
            AuthSessionResponseDto login = await LoginAsync("totpuser", "testpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
            Totp totp = await SetUpTotpAsync();
            _client.DefaultRequestHeaders.Authorization = null;
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            SettingsProvider settings = scope.ServiceProvider.GetRequiredService<SettingsProvider>();
            await settings.UpdateSettingsAsync(current => current.AuthenticationPolicy = AuthenticationPolicy.RequireTwoFactor, "http://localhost");
            using HttpResponseMessage pending = await PostLoginAsync("totpuser", "testpassword", "8.8.8.8");
            Assert.That(pending.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            UseSignInAttempt(pending);

            using HttpResponseMessage invalid = await _client.PostAsJsonAsync(verify, new { twoFactorCode = "abcdef" });
            await AssertProblemAsync(invalid, HttpStatusCode.Forbidden, "Invalid two-factor authentication code", "invalid_totp", verify);
            CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            User user = await db.Users.SingleAsync(item => item.Id == login.User.Id);
            user.TotpFailedAttempts = settings.GetServerSettings().TotpMaxFailedAttempts;
            await db.SaveChangesAsync();
            using HttpResponseMessage locked = await _client.PostAsJsonAsync(verify, new { twoFactorCode = totp.ComputeTotp() });
            await AssertProblemAsync(locked, HttpStatusCode.Forbidden, "Maximum number of TOTP verification attempts exceeded", "totp_locked", verify);
        }

        [Test]
        public async Task ChangingTwoFactorRequirement_PreservesCurrentSessionAndRefresh()
        {
            const string requirement = "/api/v1/settings/authentication-policy/require-two-factor";
            const string info = "/api/v1/server/info";
            AuthSessionResponseDto passwordSession = await LoginAsync("totpuser", "testpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passwordSession.AccessToken);
            Totp totp = await SetUpTotpAsync();

            using HttpResponseMessage forbidden = await _client.PatchAsJsonAsync(requirement, new { enabled = true, exemptOpenIdFromTwoFactor = false });
            await AssertProblemAsync(forbidden, HttpStatusCode.Forbidden,
                "Sign in with a passkey or an authenticator code to enable this setting.", "two_factor_session_required", requirement);
            Assert.That((await _client.GetFromJsonAsync<Cotton.Models.PublicServerInfo>(info))!.RequireTwoFactor, Is.False);

            _client.DefaultRequestHeaders.Authorization = null;
            using HttpResponseMessage login = await PostTotpLoginAsync(totp.ComputeTotp());
            login.EnsureSuccessStatusCode();
            AuthSessionResponseDto twoFactorSession = (await login.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!;
            _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", twoFactorSession.AccessToken);

            using HttpResponseMessage insecure = await _client.PatchAsJsonAsync("http://192.168.1.10" + requirement,
                new { enabled = true, exemptOpenIdFromTwoFactor = true });
            Assert.That(insecure.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            await AssertProblemAsync(insecure, HttpStatusCode.BadRequest,
                "Use HTTPS to require two-factor authentication.", "two_factor_https_required", requirement);
            Assert.That((await _client.GetFromJsonAsync<Cotton.Models.PublicServerInfo>(info))!.RequireTwoFactor, Is.False);

            using HttpResponseMessage enable = await _client.PatchAsJsonAsync("https://localhost" + requirement, new { enabled = true, exemptOpenIdFromTwoFactor = false });
            Assert.That(enable.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            using HttpResponseMessage diagnostics = await _client.GetAsync("/api/v1/server/security/status");
            Assert.That(diagnostics.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await _client.GetFromJsonAsync<Cotton.Models.PublicServerInfo>(info))!.RequireTwoFactor, Is.True);

            using HttpResponseMessage refresh = await _client.PostAsync(
                $"/api/v1/auth/refresh?refreshToken={Uri.EscapeDataString(twoFactorSession.RefreshToken)}", null);
            refresh.EnsureSuccessStatusCode();
            AuthSessionResponseDto renewed = (await refresh.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!;
            Assert.That(ReadAuthenticationMethod(renewed), Is.EqualTo(AuthType.TimeBasedOneTimePassword.ToString()));

            _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passwordSession.AccessToken);
            using HttpResponseMessage disable = await _client.PatchAsJsonAsync("http://192.168.1.10" + requirement, new { enabled = false, exemptOpenIdFromTwoFactor = false });
            Assert.That(disable.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That((await _client.GetFromJsonAsync<Cotton.Models.PublicServerInfo>(info))!.RequireTwoFactor, Is.False);
        }

        [Test]
        public async Task ChangingTwoFactorRequirement_RequiresRecentFactorProof()
        {
            const string requirement = "/api/v1/settings/authentication-policy/require-two-factor";
            AuthSessionResponseDto session = await LoginAsync("totpuser", "testpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            await SetUpTotpAsync();

            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<RecentFactorProof>().Invalidate(session.User.Id);

            using HttpResponseMessage response = await _client.PatchAsJsonAsync(
                "https://localhost" + requirement, new { enabled = true, exemptOpenIdFromTwoFactor = false });
            await AssertProblemAsync(response, HttpStatusCode.Forbidden,
                "Sign in with a passkey or an authenticator code to enable this setting.",
                "two_factor_session_required", requirement);
        }

        private async Task<Totp> SetUpTotpAsync()
        {
            using HttpResponseMessage setupResponse = await _client!.PostAsync("/api/v1/auth/totp/setup", null);
            setupResponse.EnsureSuccessStatusCode();
            TotpSetup setup = (await setupResponse.Content.ReadFromJsonAsync<TotpSetup>())!;
            Totp totp = new(Base32Encoding.ToBytes(setup.SecretBase32));
            using HttpResponseMessage confirm = await _client.PostAsJsonAsync(
                "/api/v1/auth/totp/confirm", new ConfirmTotpRequestDto { TwoFactorCode = totp.ComputeTotp() });
            confirm.EnsureSuccessStatusCode();
            return totp;
        }

        private Task<HttpResponseMessage> PostTotpLoginAsync(string code)
        {
            return _client!.PostAsJsonAsync("/api/v1/auth/login", new Cotton.Auth.LoginRequestDto
            {
                Username = "totpuser",
                Password = "testpassword",
                TwoFactorCode = code,
            });
        }

        private static async Task AssertProblemAsync(
            HttpResponseMessage response, HttpStatusCode status, string detail, string code, string path)
        {
            using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            JsonElement body = json.RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(response.StatusCode, Is.EqualTo(status));
                Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
                Assert.That(body.GetProperty("status").GetInt32(), Is.EqualTo((int)status));
                Assert.That(body.GetProperty("detail").GetString(), Is.EqualTo(detail));
                Assert.That(body.GetProperty("code").GetString(), Is.EqualTo(code));
                Assert.That(body.GetProperty("instance").GetString(), Is.EqualTo(path));
                Assert.That(body.GetProperty("traceId").GetString(), Is.Not.Null.And.Not.Empty);
            });
        }
    }
}
