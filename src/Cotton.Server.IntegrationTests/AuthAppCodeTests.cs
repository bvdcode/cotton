// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Auth;
using Microsoft.AspNetCore.Http;
using System.Net.Http.Headers;

namespace Cotton.Server.IntegrationTests
{
    public class AuthAppCodeTests : AuthEndpointTestBase
    {
        [Test]
        public async Task AppCode_ApprovalCreatesSessionForRequestingDevice()
        {
            Assert.That(_client, Is.Not.Null);
            TokenPairResponseDto browserSession = await LoginAsync("app-code-user", "testpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", browserSession.AccessToken);

            using HttpRequestMessage startRequest = new(HttpMethod.Post, "/api/v1/oauth/app-code/start")
            {
                Content = JsonContent.Create(new AppCodeStartRequestDto
                {
                    ApplicationName = " Desktop ",
                    ApplicationVersion = " 1.0 ",
                    DeviceName = " Laptop ",
                }),
            };
            startRequest.Headers.Add("X-Forwarded-For", "203.0.113.42");
            using HttpResponseMessage started = await _client.SendAsync(startRequest);
            started.EnsureSuccessStatusCode();
            AppCodeStartResponseDto? start = await started.Content.ReadFromJsonAsync<AppCodeStartResponseDto>();
            Assert.That(start, Is.Not.Null);

            using HttpResponseMessage details = await _client.GetAsync($"/api/v1/oauth/app-code/{start!.ApprovalId:D}");
            details.EnsureSuccessStatusCode();
            AppCodeDetailsDto? pending = await details.Content.ReadFromJsonAsync<AppCodeDetailsDto>();
            Assert.Multiple(() =>
            {
                Assert.That(pending?.ApplicationName, Is.EqualTo("Desktop"));
                Assert.That(pending?.Origin, Is.EqualTo("203.0.113.42"));
                Assert.That(pending?.Status, Is.EqualTo("pending"));
            });

            TokenPairResponseDto deviceSession = await ApproveAsync(start);
            Assert.That(deviceSession.AccessToken, Is.Not.Empty);

            using HttpResponseMessage consumed = await _client.PostAsJsonAsync(
                "/api/v1/oauth/app-code/poll", new AppCodePollRequestDto { PollToken = start.PollToken });
            Assert.That(consumed.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }

        [Test]
        public async Task AppCode_OpenIdExemptionFollowsApprovingSessionAcrossRefresh()
        {
            AuthSessionResponseDto password = await LoginAsync("app-code-user", "testpassword");
            TokenPairResponseDto passwordApp = await ApproveAsync(await StartAppAsync(password));
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            SettingsProvider settings = scope.ServiceProvider.GetRequiredService<SettingsProvider>();
            await settings.UpdateSettingsAsync(current =>
                current.AuthenticationPolicy = AuthenticationPolicy.RequireTwoFactorExceptOpenId, "http://localhost");

            CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            User user = await db.Users.SingleAsync(u => u.Id == password.User.Id);
            IHttpContextAccessor accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            accessor.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            accessor.HttpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
            AuthSessionIssuer issuer = scope.ServiceProvider.GetRequiredService<AuthSessionIssuer>();
            AuthSessionResponseDto openId = await issuer.SignInAsync(user, false, AuthType.OpenIdConnect);
            accessor.HttpContext = null;
            TokenPairResponseDto openIdApp = await ApproveAsync(await StartAppAsync(openId));

            await AssertAppAccessAsync(passwordApp, HttpStatusCode.Forbidden);
            await AssertAppAccessAsync(await RefreshAsync(passwordApp), HttpStatusCode.Forbidden);
            await AssertAppAccessAsync(openIdApp, HttpStatusCode.NoContent);
            TokenPairResponseDto renewed = await RefreshAsync(openIdApp);
            await AssertAppAccessAsync(renewed, HttpStatusCode.NoContent);
            TokenPairResponseDto rotated = await RefreshAsync(renewed);
            await AssertAppAccessAsync(rotated, HttpStatusCode.NoContent);

            await settings.UpdateSettingsAsync(current =>
                current.AuthenticationPolicy = AuthenticationPolicy.RequireTwoFactor, "http://localhost");
            await AssertAppAccessAsync(rotated, HttpStatusCode.Forbidden);
        }

        [Test]
        public async Task AppCode_RefreshRejectsAlteredApproval()
        {
            AuthSessionResponseDto browser = await LoginAsync("app-code-user", "testpassword");
            TokenPairResponseDto app = await ApproveAsync(await StartAppAsync(browser));
            string alteredToken = AuthSessionIssuer.OpenIdApprovalPrefix + app.RefreshToken;
            using HttpResponseMessage changed = await _client!.PostAsync(
                "/api/v1/auth/refresh?refreshToken=" + Uri.EscapeDataString(alteredToken), null);
            Assert.That(changed.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            await RefreshAsync(app);
        }

        [Test]
        public async Task AppCode_DeniedRequestCannotBeApproved()
        {
            TokenPairResponseDto browserSession = await LoginAsync("app-code-denied-user", "testpassword");
            AppCodeStartResponseDto start = await StartAppAsync(browserSession);
            using HttpResponseMessage denied = await _client!.PostAsync(
                $"/api/v1/oauth/app-code/{start.ApprovalId:D}/deny", null);
            denied.EnsureSuccessStatusCode();
            using HttpResponseMessage polled = await _client.PostAsJsonAsync(
                "/api/v1/oauth/app-code/poll", new AppCodePollRequestDto { PollToken = start.PollToken });
            Assert.That(polled.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        }

        private async Task<AppCodeStartResponseDto> StartAppAsync(TokenPairResponseDto browser)
        {
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", browser.AccessToken);
            using HttpResponseMessage started = await _client.PostAsJsonAsync(
                "/api/v1/oauth/app-code/start", new AppCodeStartRequestDto { ApplicationName = "Desktop" });
            started.EnsureSuccessStatusCode();
            return (await started.Content.ReadFromJsonAsync<AppCodeStartResponseDto>())!;
        }

        private async Task<TokenPairResponseDto> ApproveAsync(AppCodeStartResponseDto start)
        {
            using HttpResponseMessage approved = await _client!.PostAsync(
                $"/api/v1/oauth/app-code/{start.ApprovalId:D}/approve", null);
            approved.EnsureSuccessStatusCode();
            _client.DefaultRequestHeaders.Authorization = null;
            using HttpResponseMessage polled = await _client.PostAsJsonAsync(
                "/api/v1/oauth/app-code/poll", new AppCodePollRequestDto { PollToken = start.PollToken });
            polled.EnsureSuccessStatusCode();
            return (await polled.Content.ReadFromJsonAsync<TokenPairResponseDto>())!;
        }

        private async Task<TokenPairResponseDto> RefreshAsync(TokenPairResponseDto session)
        {
            _client!.DefaultRequestHeaders.Authorization = null;
            using HttpResponseMessage refresh = await _client.PostAsync(
                "/api/v1/auth/refresh?refreshToken=" + Uri.EscapeDataString(session.RefreshToken!), null);
            refresh.EnsureSuccessStatusCode();
            return (await refresh.Content.ReadFromJsonAsync<TokenPairResponseDto>())!;
        }

        private async Task AssertAppAccessAsync(TokenPairResponseDto session, HttpStatusCode expected)
        {
            Assert.That(ReadAuthenticationMethod(session), Is.EqualTo(nameof(AuthType.OAuth)));
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            using HttpResponseMessage result = await _client.GetAsync("/api/v1/auth/factor-status");
            Assert.That(result.StatusCode, Is.EqualTo(expected));
        }
    }
}
