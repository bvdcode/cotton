// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Email;
using Cotton.Localization;
using Cotton.Server.Auth;
using Cotton.Server.Handlers.Auth;
using Cotton.Server.Handlers.Auth.Recovery;
using Cotton.Server.Models;
using Cotton.Server.Models.Results;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using OtpNet;
using System.Net.Http.Headers;

namespace Cotton.Server.IntegrationTests
{
    public class RecoveryCodeTests : AuthEndpointTestBase
    {
        private const string Login = "/api/v1/auth/login";
        private const string Codes = "/api/v1/auth/recovery-codes";

        [Test]
        public async Task Recovery_ConfirmingOneSetupExpiresOtherTicketsButKeepsUnusedCodes()
        {
            AuthSessionResponseDto session = await LoginAsync("alice", "oldpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            (_, string[] codes) = await EnrollAsync();
            _client.DefaultRequestHeaders.Authorization = null;
            using HttpResponseMessage first = await BeginAsync(codes[0]);
            using HttpResponseMessage second = await BeginAsync(codes[1]);
            FactorRecoverySetup winner = (await first.Content.ReadFromJsonAsync<FactorRecoverySetup>())!;
            FactorRecoverySetup stale = (await second.Content.ReadFromJsonAsync<FactorRecoverySetup>())!;

            using HttpResponseMessage finish = await FinishAsync(winner.Ticket,
                new Totp(Base32Encoding.ToBytes(winner.Setup.SecretBase32)).ComputeTotp());
            finish.EnsureSuccessStatusCode();
            using HttpResponseMessage retry = await FinishAsync(stale.Ticket,
                new Totp(Base32Encoding.ToBytes(stale.Setup.SecretBase32)).ComputeTotp());
            Assert.That(retry.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await retry.Content.ReadAsStringAsync(), Does.Contain("factor_recovery_expired"));
            using HttpResponseMessage fresh = await BeginAsync(codes[1]);
            fresh.EnsureSuccessStatusCode();
        }

        [Test]
        public async Task Recovery_QueuedDisableCannotRemoveReplacementAuthenticatorOrUnusedCodes()
        {
            AuthSessionResponseDto session = await LoginAsync("alice", "oldpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            (Totp original, string[] codes) = await EnrollAsync();
            _client.DefaultRequestHeaders.Authorization = null;
            string sid = ReadSessionId(await SignInWithTotpAsync(original));
            using HttpResponseMessage start = await BeginAsync(codes[0]);
            start.EnsureSuccessStatusCode();
            FactorRecoverySetup setup = (await start.Content.ReadFromJsonAsync<FactorRecoverySetup>())!;
            Totp replacement = new(Base32Encoding.ToBytes(setup.Setup.SecretBase32));

            await using AsyncServiceScope recoveryScope = _customFactory!.Services.CreateAsyncScope();
            await using AsyncServiceScope disableScope = _customFactory.Services.CreateAsyncScope();
            CottonDbContext db = recoveryScope.ServiceProvider.GetRequiredService<CottonDbContext>();
            FinishFactorRecoveryRequestHandler recovery = ActivatorUtilities.CreateInstance<FinishFactorRecoveryRequestHandler>(recoveryScope.ServiceProvider);
            DisableTotpRequestHandler disable = ActivatorUtilities.CreateInstance<DisableTotpRequestHandler>(disableScope.ServiceProvider);
            CancellationToken ct = TestContext.CurrentContext.CancellationToken;
            Task<TotpOperationResult>? queued = null;
            db.SavingChanges += (_, _) =>
            {
                Assert.That(disableScope.ServiceProvider.GetRequiredService<RecentFactorProof>().Has(session.User.Id, sid), Is.True);
                queued = disable.Handle(new(session.User.Id, sid, "oldpassword", IPAddress.Loopback, "test"), ct);
                Assert.That(queued.IsCompleted, Is.False);
            };

            ActionResult result = await recovery.Handle(new(setup.Ticket, replacement.ComputeTotp()), ct);
            Assert.That(result, Is.TypeOf<NoContentResult>());
            Assert.That(queued, Is.Not.Null);
            Assert.That((await queued!).Status, Is.EqualTo(TotpOperationStatus.RecentFactorRequired));
            await SignInWithTotpAsync(replacement);
            using HttpResponseMessage unused = await BeginAsync(codes[1]);
            unused.EnsureSuccessStatusCode();
        }

        [Test]
        public async Task Reissue_WaitsForRecoveryAndRejectsRevokedProof()
        {
            AuthSessionResponseDto session = await LoginAsync("alice", "oldpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            (Totp original, string[] codes) = await EnrollAsync();
            _client.DefaultRequestHeaders.Authorization = null;
            string sid = ReadSessionId(await SignInWithTotpAsync(original));
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            RecentFactorProof proof = scope.ServiceProvider.GetRequiredService<RecentFactorProof>();
            UserFactors factors = scope.ServiceProvider.GetRequiredService<UserFactors>();
            ReplaceRecoveryCodesRequestHandler handler = ActivatorUtilities.CreateInstance<ReplaceRecoveryCodesRequestHandler>(scope.ServiceProvider);
            CancellationToken ct = TestContext.CurrentContext.CancellationToken;
            Task<ActionResult<string[]>> queued;
            await using (await factors.EnterAsync(session.User.Id, ct))
            {
                Assert.That(proof.Has(session.User.Id, sid), Is.True);
                queued = handler.Handle(new(session.User.Id, sid), ct);
                proof.Invalidate(session.User.Id);
            }
            Assert.That((await queued).Result, Is.TypeOf<ApiProblemResult>());
            using HttpResponseMessage unused = await BeginAsync(codes[0]);
            unused.EnsureSuccessStatusCode();
        }

        [Test]
        public async Task Recovery_RevokesRecentProofAcrossSessionsWithoutSigningOut()
        {
            AuthSessionResponseDto session = await LoginAsync("alice", "oldpassword");
            HttpClient client = _client!;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            (Totp original, string[] codes) = await EnrollAsync();
            client.DefaultRequestHeaders.Authorization = null;
            string first = await SignInWithTotpAsync(original);
            string second = await SignInWithTotpAsync(original);
            using HttpResponseMessage start = await BeginAsync(codes[0]);
            start.EnsureSuccessStatusCode();
            FactorRecoverySetup setup = (await start.Content.ReadFromJsonAsync<FactorRecoverySetup>())!;
            Totp replacement = new(Base32Encoding.ToBytes(setup.Setup.SecretBase32));
            using HttpResponseMessage finish = await FinishAsync(setup.Ticket, replacement.ComputeTotp());
            finish.EnsureSuccessStatusCode();

            foreach (string token in new[] { first, second })
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using HttpResponseMessage sessions = await client.GetAsync("/api/v1/auth/sessions");
                sessions.EnsureSuccessStatusCode();
                using HttpResponseMessage options = await client.PostAsJsonAsync("/api/v1/auth/passkeys/registration/options", new { });
                using HttpResponseMessage reissue = await client.PostAsync(Codes, null);
                Assert.That(options.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(await options.Content.ReadAsStringAsync(), Does.Contain("recent_factor_required"));
                Assert.That(reissue.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(await reissue.Content.ReadAsStringAsync(), Does.Contain("recent_factor_required"));
            }
            client.DefaultRequestHeaders.Authorization = null;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await SignInWithTotpAsync(replacement));
            using HttpResponseMessage allowed = await client.PostAsync(Codes, null);
            allowed.EnsureSuccessStatusCode();
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task RemovingFactor_RevokesRecentProofButKeepsSessions(bool removePasskey)
        {
            AuthSessionResponseDto login = await LoginAsync("alice", "oldpassword");
            HttpClient client = _client!;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
            (Totp totp, _) = await EnrollAsync();
            client.DefaultRequestHeaders.Authorization = null;
            string first = await SignInWithTotpAsync(totp);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", first);
            using PasskeyTestAuthenticator authenticator = new();
            using HttpResponseMessage options = await client.PostAsJsonAsync("/api/v1/auth/passkeys/registration/options", new { });
            options.EnsureSuccessStatusCode();
            PasskeyRegistrationOptionsResponseDto start = (await options.Content.ReadFromJsonAsync<PasskeyRegistrationOptionsResponseDto>())!;
            using HttpResponseMessage key = await client.PostAsJsonAsync("/api/v1/auth/passkeys/registration/verify",
                new FinishPasskeyRegistrationRequestDto { RequestId = start.RequestId, Credential = authenticator.Register(start.Options) });
            key.EnsureSuccessStatusCode();
            Guid keyId = (await key.Content.ReadFromJsonAsync<PasskeyCredentialDto>())!.Id;
            client.DefaultRequestHeaders.Authorization = null;
            using HttpResponseMessage challenge = await client.PostAsJsonAsync("/api/v1/auth/passkeys/assertion/options", new { username = "alice" });
            challenge.EnsureSuccessStatusCode();
            PasskeyAssertionOptionsResponseDto assertion = (await challenge.Content.ReadFromJsonAsync<PasskeyAssertionOptionsResponseDto>())!;
            using HttpResponseMessage signedIn = await client.PostAsJsonAsync("/api/v1/auth/passkeys/assertion/verify",
                new FinishPasskeyAssertionRequestDto { RequestId = assertion.RequestId, Credential = authenticator.Assert(assertion.Options, null) });
            signedIn.EnsureSuccessStatusCode();
            string second = (await signedIn.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!.AccessToken;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", removePasskey ? first : second);

            using HttpRequestMessage remove = removePasskey
                ? new(HttpMethod.Delete, $"/api/v1/auth/passkeys/{keyId}")
                : new(HttpMethod.Delete, "/api/v1/auth/totp/disable") { Content = JsonContent.Create(new { password = "oldpassword" }) };
            using HttpResponseMessage removed = await client.SendAsync(remove);
            removed.EnsureSuccessStatusCode();
            foreach (string token in new[] { first, second })
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using HttpResponseMessage sessions = await client.GetAsync("/api/v1/auth/sessions");
                sessions.EnsureSuccessStatusCode();
                using HttpResponseMessage reissue = await client.PostAsync(Codes, null);
                Assert.That(reissue.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(await reissue.Content.ReadAsStringAsync(), Does.Contain("recent_factor_required"));
            }
        }

        private async Task<string> SignInWithTotpAsync(Totp totp)
        {
            using HttpResponseMessage signIn = await _client!.PostAsJsonAsync(Login,
                new { username = "alice", password = "oldpassword", twoFactorCode = totp.ComputeTotp() });
            signIn.EnsureSuccessStatusCode();
            return (await signIn.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!.AccessToken;
        }

        [Test]
        public async Task Recovery_AmbiguousEmailRejectsProof_AndUniqueUsernameStillWorks()
        {
            AuthSessionResponseDto session = await LoginAsync("alice", "oldpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            (_, string[] codes) = await EnrollAsync();
            const string email = "shared@example.test";
            await using (AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope())
            {
                CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
                User user = await db.Users.SingleAsync(item => item.Id == session.User.Id);
                user.Email = email;
                await db.SaveChangesAsync();
            }
            using HttpResponseMessage other = await _client.PostAsJsonAsync("/api/v1/users",
                new { username = "other", email, password = "DifferentPass_123", role = UserRole.User });
            other.EnsureSuccessStatusCode();
            _client.DefaultRequestHeaders.Authorization = null;

            using HttpResponseMessage ambiguous = await _client.PostAsJsonAsync(Codes + "/setup",
                new { username = email, password = "oldpassword", recoveryCode = codes[0] });
            Assert.That(ambiguous.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await ambiguous.Content.ReadAsStringAsync(), Does.Contain("invalid_recovery_proof"));
            using HttpResponseMessage unique = await BeginAsync(codes[0]);
            unique.EnsureSuccessStatusCode();
        }

        [Test]
        public async Task Recovery_ExpiredSignInDoesNotUndoConfirmedAuthenticator()
        {
            AuthSessionResponseDto session = await LoginAsync("alice", "oldpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            (_, string[] codes) = await EnrollAsync();
            _client.DefaultRequestHeaders.Authorization = null;
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            SettingsProvider settings = scope.ServiceProvider.GetRequiredService<SettingsProvider>();
            await settings.UpdateSettingsAsync(current => current.AuthenticationPolicy = AuthenticationPolicy.RequireTwoFactor, "http://localhost");
            using HttpResponseMessage challenge = await PostLoginAsync("alice", "oldpassword", "8.8.8.8");
            Assert.That(challenge.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            string cookie = UseSignInAttempt(challenge);
            using HttpResponseMessage recovery = await _client.PostAsJsonAsync(Login + "/factor/recover", codes[0]);
            recovery.EnsureSuccessStatusCode();
            FactorRecoverySetup setup = (await recovery.Content.ReadFromJsonAsync<FactorRecoverySetup>())!;
            scope.ServiceProvider.GetRequiredService<IMemoryCache>().Remove((typeof(PendingFactorSignIn), cookie.Split('=', 2)[1]));

            string otp = new Totp(Base32Encoding.ToBytes(setup.Setup.SecretBase32)).ComputeTotp();
            using HttpResponseMessage confirmed = await FinishAsync(setup.Ticket, otp);
            confirmed.EnsureSuccessStatusCode();
            using HttpResponseMessage expired = await _client.PostAsJsonAsync(Login + "/factor/totp/verify", new { twoFactorCode = otp });
            Assert.That(expired.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await expired.Content.ReadAsStringAsync(), Does.Contain("sign_in_factor_expired"));
            _client.DefaultRequestHeaders.Remove("Cookie");
            using HttpResponseMessage reused = await BeginAsync(codes[0]);
            Assert.That(reused.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            using HttpResponseMessage next = await _client.PostAsJsonAsync(Login,
                new { username = "alice", password = "oldpassword", twoFactorCode = otp });
            next.EnsureSuccessStatusCode();
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public async Task Recovery_DeliveryFailureDoesNotUndoConfirmationOrBlockOtherChannel(bool failNotification, bool failEmail)
        {
            AuthSessionResponseDto session = await LoginAsync("alice", "oldpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            (_, string[] codes) = await EnrollAsync();
            _client.DefaultRequestHeaders.Authorization = null;
            using HttpResponseMessage recovery = await BeginAsync(codes[0]);
            recovery.EnsureSuccessStatusCode();
            FactorRecoverySetup setup = (await recovery.Content.ReadFromJsonAsync<FactorRecoverySetup>())!;
            RecordingNotificationsProvider notifications = _notifications!;
            notifications.Emails.Clear();
            notifications.Notifications.Clear();
            notifications.ThrowOnNotification = failNotification;
            notifications.ThrowOnEmail = failEmail;

            string otp = new Totp(Base32Encoding.ToBytes(setup.Setup.SecretBase32)).ComputeTotp();
            using HttpResponseMessage confirmed = await FinishAsync(setup.Ticket, otp);

            Assert.That(confirmed.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(notifications.Notifications, Has.Count.EqualTo(failNotification ? 0 : 1));
            Assert.That(notifications.Emails, Has.Count.EqualTo(failEmail ? 0 : 1));
        }

        [Test]
        public async Task Recovery_RequiresPrimaryProofAndConsumesOneCodeAfterNewFactorConfirmation()
        {
            AuthSessionResponseDto session = await LoginAsync("alice", "oldpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            (Totp original, string[] first) = await EnrollAsync();
            Assert.That(first.Distinct().Count(), Is.EqualTo(10));

            using HttpResponseMessage weak = await _client.PostAsync(Codes, null);
            Assert.That(weak.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            using HttpResponseMessage signIn = await _client.PostAsJsonAsync(Login,
                new { username = "alice", password = "oldpassword", twoFactorCode = original.ComputeTotp() });
            signIn.EnsureSuccessStatusCode();
            AuthSessionResponseDto strong = (await signIn.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!;
            _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", strong.AccessToken);
            using HttpResponseMessage replacement = await _client.PostAsync(Codes, null);
            replacement.EnsureSuccessStatusCode();
            string[] batch = (await replacement.Content.ReadFromJsonAsync<string[]>())!;
            Assert.That(batch.Intersect(first), Is.Empty);
            _client.DefaultRequestHeaders.Authorization = null;

            Assert.That((await BeginAsync(first[0])).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await BeginAsync(batch[0], "badpassword")).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            using HttpResponseMessage valid = await BeginAsync(batch[0]);
            valid.EnsureSuccessStatusCode();
            FactorRecoverySetup setup = (await valid.Content.ReadFromJsonAsync<FactorRecoverySetup>())!;
            string otp = new Totp(Base32Encoding.ToBytes(setup.Setup.SecretBase32)).ComputeTotp();
            RecordingNotificationsProvider notifications = _notifications!;
            notifications.Emails.Clear();
            notifications.Notifications.Clear();
            using HttpResponseMessage invalid = await FinishAsync(setup.Ticket, "abc");
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(notifications.Emails, Is.Empty);
            Assert.That(notifications.Notifications, Is.Empty);
            HttpResponseMessage[] results = await Task.WhenAll(FinishAsync(setup.Ticket, otp), FinishAsync(setup.Ticket, otp));
            Assert.That(results.Select(result => result.StatusCode), Is.EquivalentTo(new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict }));
            var (owner, priority, metadata) = notifications.Notifications.Single();
            var (recipient, template, parameters, _, _) = notifications.Emails.Single();
            Assert.That(owner, Is.EqualTo(session.User.Id));
            Assert.That(priority, Is.EqualTo(NotificationPriority.High));
            Assert.That(metadata![NotificationTemplateMetadata.TitleKey], Is.EqualTo(NotificationTemplateKeys.OtpRecoveredTitle));
            Assert.That(metadata[NotificationTemplateMetadata.ContentKey], Is.EqualTo(NotificationTemplateKeys.OtpRecoveredContent));
            Assert.That(recipient, Is.EqualTo(owner));
            Assert.That(template, Is.EqualTo(EmailTemplate.SecurityAlert));
            Assert.That(parameters[EmailTemplateParameterNames.SecurityTitle], Is.EqualTo(NotificationTemplates.OtpRecoveredTitle));
            Assert.That(parameters[EmailTemplateParameterNames.SecurityContent], Is.EqualTo(NotificationTemplates.OtpRecoveredContent));
            Assert.That((await BeginAsync(batch[0])).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            using HttpResponseMessage after = await _client.PostAsJsonAsync(Login, new { username = "alice", password = "oldpassword", twoFactorCode = otp });
            after.EnsureSuccessStatusCode();
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            List<UserRecoveryCode> rows = await db.UserRecoveryCodes.ToListAsync();
            Assert.That(rows, Has.Count.EqualTo(9));
            Assert.That(rows.All(row => row.CodeHash.Length == SHA256.HashSizeInBytes && row.UserId == session.User.Id), Is.True);
        }

        [Test]
        public async Task PasswordReset_ClearsEnrolledFactorAndInvalidatesPendingRecovery()
        {
            AuthSessionResponseDto session = await LoginAsync("alice", "oldpassword");
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            (Totp original, string[] codes) = await EnrollAsync();
            using HttpResponseMessage otherUser = await _client.PostAsJsonAsync("/api/v1/users",
                new { username = "other", email = "other@example.test", password = "DifferentPass_123", role = UserRole.User });
            otherUser.EnsureSuccessStatusCode();
            using HttpResponseMessage wrongOwner = await _client.PostAsJsonAsync(Codes + "/setup",
                new { username = "other", password = "DifferentPass_123", recoveryCode = codes[0] });
            Assert.That(wrongOwner.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            using HttpResponseMessage pending = await BeginAsync(codes[0]);
            pending.EnsureSuccessStatusCode();
            FactorRecoverySetup setup = (await pending.Content.ReadFromJsonAsync<FactorRecoverySetup>())!;
            string resetToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            await using (AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope())
            {
                CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
                User alice = await db.Users.SingleAsync(user => user.Id == session.User.Id);
                SettingsProvider settings = scope.ServiceProvider.GetRequiredService<SettingsProvider>();
                alice.TotpFailedAttempts = settings.GetServerSettings().TotpMaxFailedAttempts;
                alice.PasswordResetToken = AuthSessionIssuer.HashRefreshToken(resetToken);
                alice.PasswordResetTokenSentAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
            _client.DefaultRequestHeaders.Authorization = null;
            using HttpResponseMessage locked = await _client.PostAsJsonAsync(Login,
                new { username = "alice", password = "oldpassword", twoFactorCode = original.ComputeTotp() });
            Assert.That(locked.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await locked.Content.ReadAsStringAsync(), Does.Contain("totp_locked"));
            using HttpResponseMessage reset = await _client.PostAsJsonAsync("/api/v1/auth/reset-password",
                new { token = resetToken, newPassword = "ReplacementPass_234" });
            reset.EnsureSuccessStatusCode();
            Assert.That(await GetTotpFailedAttemptsAsync("alice"), Is.Zero);
            await using (AsyncServiceScope scope = _customFactory.Services.CreateAsyncScope())
            {
                CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
                User alice = await db.Users.SingleAsync(user => user.Username == "alice");
                Assert.Multiple(() =>
                {
                    Assert.That(alice.IsTotpEnabled, Is.False);
                    Assert.That(alice.TotpSecretEncrypted, Is.Null);
                    Assert.That(alice.TotpEnabledAt, Is.Null);
                });
            }
            string newOtp = new Totp(Base32Encoding.ToBytes(setup.Setup.SecretBase32)).ComputeTotp();
            using HttpResponseMessage outdated = await FinishAsync(setup.Ticket, newOtp);
            Assert.That(outdated.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            using HttpResponseMessage weak = await PostLoginAsync("alice", "ReplacementPass_234", "8.8.8.8");
            weak.EnsureSuccessStatusCode();
            using HttpResponseMessage usable = await BeginAsync(codes[0], "ReplacementPass_234");
            usable.EnsureSuccessStatusCode();
        }

        private Task<HttpResponseMessage> BeginAsync(string recoveryCode, string password = "oldpassword") =>
            _client!.PostAsJsonAsync(Codes + "/setup", new { username = "alice", password, recoveryCode });

        private Task<HttpResponseMessage> FinishAsync(string ticket, string twoFactorCode) =>
            _client!.PostAsJsonAsync(Codes + "/confirm", new { ticket, twoFactorCode });

        private async Task<(Totp, string[])> EnrollAsync()
        {
            using HttpResponseMessage start = await _client!.PostAsync("/api/v1/auth/totp/setup", null);
            start.EnsureSuccessStatusCode();
            TotpSetup setup = (await start.Content.ReadFromJsonAsync<TotpSetup>())!;
            Totp totp = new(Base32Encoding.ToBytes(setup.SecretBase32));
            using HttpResponseMessage confirmed = await _client.PostAsJsonAsync("/api/v1/auth/totp/confirm", new { twoFactorCode = totp.ComputeTotp() });
            confirmed.EnsureSuccessStatusCode();
            return (totp, (await confirmed.Content.ReadFromJsonAsync<string[]>())!);
        }
    }
}
