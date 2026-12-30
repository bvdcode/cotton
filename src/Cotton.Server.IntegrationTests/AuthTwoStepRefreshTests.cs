// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using EasyExtensions.EntityFrameworkCore.Database;
using System.Net.Http.Headers;

namespace Cotton.Server.IntegrationTests
{
    public class AuthTwoStepRefreshTests : AuthEndpointTestBase
    {
        [Test]
        public async Task Confirm_MissingToken_ReturnsTheRefreshNotFoundContract()
        {
            using HttpResponseMessage response = await _client!.PostAsync("/api/v1/auth/refresh/confirm", null);
            using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Multiple(() =>
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
                Assert.That(body.RootElement.GetProperty("detail").GetString(), Is.EqualTo("Refresh token was not provided."));
                Assert.That(body.RootElement.GetProperty("code").GetString(), Is.EqualTo("not_found"));
            });
        }

        [Test]
        public async Task Confirm_RevokesOlderTokensAfterLostRefreshResponse()
        {
            AuthSessionResponseDto first = await LoginAsync("testuser", "testpassword");
            AuthSessionResponseDto second = await RefreshAsync(first.RefreshToken!, true);
            AuthSessionResponseDto third = await RefreshAsync(first.RefreshToken!, true);

            using HttpResponseMessage confirmation = await ConfirmAsync(third.RefreshToken!);
            Assert.That(confirmation.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            await AssertRefreshNotFoundAsync(first.RefreshToken!);
            await AssertRefreshNotFoundAsync(second.RefreshToken!);
            AuthSessionResponseDto current = await RefreshAsync(third.RefreshToken!);
            Assert.That(current.RefreshToken, Is.Not.EqualTo(third.RefreshToken!));
        }

        [Test]
        public async Task Confirm_RevokesTokensFromAnUnconfirmedRotationChain()
        {
            AuthSessionResponseDto first = await LoginAsync("testuser", "testpassword");
            AuthSessionResponseDto second = await RefreshAsync(first.RefreshToken!, true);
            AuthSessionResponseDto third = await RefreshAsync(second.RefreshToken!, true);

            using HttpResponseMessage confirmation = await ConfirmAsync(third.RefreshToken!);
            Assert.That(confirmation.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            await AssertRefreshNotFoundAsync(first.RefreshToken!);
            await AssertRefreshNotFoundAsync(second.RefreshToken!);
            await RefreshAsync(third.RefreshToken!);
        }

        [Test]
        public async Task LateConfirm_DoesNotRevokeANewerRotation()
        {
            AuthSessionResponseDto first = await LoginAsync("testuser", "testpassword");
            AuthSessionResponseDto second = await RefreshAsync(first.RefreshToken!, true);
            AuthSessionResponseDto third = await RefreshAsync(second.RefreshToken!, true);

            using HttpResponseMessage confirmation = await ConfirmAsync(second.RefreshToken!);
            Assert.That(confirmation.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            AuthSessionResponseDto current = await RefreshAsync(third.RefreshToken!);
            Assert.That(current.RefreshToken, Is.Not.EqualTo(third.RefreshToken!));
        }

        [Test]
        public async Task Confirm_IsIdempotentAndRevokedTokensReturnNotFound()
        {
            AuthSessionResponseDto first = await LoginAsync("testuser", "testpassword");
            AuthSessionResponseDto second = await RefreshAsync(first.RefreshToken!, true);

            using HttpResponseMessage firstConfirmation = await ConfirmAsync(second.RefreshToken!);
            using HttpResponseMessage repeatedConfirmation = await ConfirmAsync(second.RefreshToken!);
            Assert.Multiple(() =>
            {
                Assert.That(firstConfirmation.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
                Assert.That(repeatedConfirmation.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            });
            await AssertRefreshNotFoundAsync(first.RefreshToken!);
            using HttpResponseMessage revokedConfirmation = await ConfirmAsync(first.RefreshToken!);
            Assert.That(revokedConfirmation.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }

        [Test]
        public async Task Confirm_DoesNotRevokeAnotherSessionOfTheSameUser()
        {
            AuthSessionResponseDto first = await LoginAsync("testuser", "testpassword");
            AuthSessionResponseDto other = await LoginAsync("testuser", "testpassword");
            AuthSessionResponseDto replacement = await RefreshAsync(first.RefreshToken!, true);

            using HttpResponseMessage confirmation = await ConfirmAsync(replacement.RefreshToken!);
            Assert.That(confirmation.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            AuthSessionResponseDto otherReplacement = await RefreshAsync(other.RefreshToken!);
            Assert.That(otherReplacement.RefreshToken, Is.Not.EqualTo(other.RefreshToken!));
        }

        [Test]
        public async Task Confirm_WithNullSessionId_DoesNotRevokeOlderNullSessionToken()
        {
            AuthSessionResponseDto first = await LoginAsync("testuser", "testpassword");
            AuthSessionResponseDto second = await LoginAsync("testuser", "testpassword");
            await using (AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope())
            {
                CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
                List<ExtendedRefreshToken> tokens = await db.RefreshTokens
                    .Where(row => row.UserId == first.User.Id)
                    .ToListAsync();
                foreach (ExtendedRefreshToken token in tokens)
                {
                    token.SessionId = null;
                }

                await db.SaveChangesAsync();
            }

            using HttpResponseMessage confirmation = await ConfirmAsync(second.RefreshToken!);
            Assert.That(confirmation.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            await using AsyncServiceScope verificationScope = _customFactory.Services.CreateAsyncScope();
            CottonDbContext verificationDb = verificationScope.ServiceProvider.GetRequiredService<CottonDbContext>();
            DateTime? firstRevokedAt = await verificationDb.RefreshTokens
                .Where(row => row.Token == AuthSessionIssuer.HashRefreshToken(first.RefreshToken!))
                .Select(row => row.RevokedAt)
                .SingleAsync();
            Assert.That(firstRevokedAt, Is.Null);
        }

        [Test]
        public async Task Confirm_PreservesAccessTokensFromTheSameSession()
        {
            AuthSessionResponseDto first = await LoginAsync("testuser", "testpassword");
            AuthSessionResponseDto replacement = await RefreshAsync(first.RefreshToken!, true);

            using HttpResponseMessage confirmation = await ConfirmAsync(replacement.RefreshToken!);
            Assert.That(confirmation.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer", first.AccessToken);
            using HttpResponseMessage me = await _client.GetAsync("/api/v1/auth/me");
            Assert.That(me.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task LogoutOrSessionRevokeBeforeConfirm_RevokesThePendingPair(bool logout)
        {
            AuthSessionResponseDto first = await LoginAsync("testuser", "testpassword");
            AuthSessionResponseDto replacement = await RefreshAsync(first.RefreshToken!, true);
            if (logout)
            {
                using HttpResponseMessage response = await _client!.PostAsync(
                    "/api/v1/auth/logout?refreshToken=" + Uri.EscapeDataString(replacement.RefreshToken!), null);
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }
            else
            {
                _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                    "Bearer", replacement.AccessToken);
                string sessionId = ReadSessionId(replacement.AccessToken);
                using HttpResponseMessage response = await _client.DeleteAsync(
                    "/api/v1/auth/sessions/" + Uri.EscapeDataString(sessionId));
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                _client.DefaultRequestHeaders.Authorization = null;
            }

            using HttpResponseMessage confirmation = await ConfirmAsync(replacement.RefreshToken!);
            Assert.That(confirmation.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            await AssertRefreshNotFoundAsync(first.RefreshToken!);
        }

        [Test]
        public async Task TwoStepRefresh_WithNullSessionId_RevokesTheOldTokenAndStartsANewSession()
        {
            AuthSessionResponseDto first = await LoginAsync("testuser", "testpassword");
            await using (AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope())
            {
                CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
                ExtendedRefreshToken token = await db.RefreshTokens.SingleAsync(row =>
                    row.Token == AuthSessionIssuer.HashRefreshToken(first.RefreshToken!));
                token.SessionId = null;
                await db.SaveChangesAsync();
            }

            AuthSessionResponseDto replacement = await RefreshAsync(first.RefreshToken!, true);
            Assert.That(ReadSessionId(replacement.AccessToken), Is.Not.Empty);
            await AssertRefreshNotFoundAsync(first.RefreshToken!);
        }

        private async Task<AuthSessionResponseDto> RefreshAsync(string refreshToken, bool twoStep = false)
        {
            string path = "/api/v1/auth/refresh?refreshToken=" + Uri.EscapeDataString(refreshToken);
            if (twoStep)
            {
                path += "&twoStep=true";
            }

            using HttpResponseMessage response = await _client!.PostAsync(path, null);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!;
        }

        private Task<HttpResponseMessage> ConfirmAsync(string refreshToken)
        {
            return _client!.PostAsync(
                "/api/v1/auth/refresh/confirm?refreshToken=" + Uri.EscapeDataString(refreshToken), null);
        }

        private async Task AssertRefreshNotFoundAsync(string refreshToken)
        {
            using HttpResponseMessage response = await _client!.PostAsync(
                "/api/v1/auth/refresh?refreshToken=" + Uri.EscapeDataString(refreshToken), null);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }
    }
}
