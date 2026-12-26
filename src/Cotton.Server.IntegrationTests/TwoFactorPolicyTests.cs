// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Auth;
using Cotton.Server.Handlers.Auth;
using Cotton.Server.Handlers.Auth.Passkeys;
using Cotton.Server.Models;
using Cotton.Server.Models.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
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
        public async Task SignIn_PasswordChangedAfterChallenge_ExpiresReadAndSetup()
        {
            await BeginAdminFactorAsync();
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            User user = await db.Users.SingleAsync(item => item.Username == "admin");
            user.PasswordPhc = "changed";
            await db.SaveChangesAsync();

            using HttpResponseMessage read = await _client!.GetAsync(Factor);
            using HttpResponseMessage setup = await _client.PostAsync(Factor + "/totp/setup", null);
            foreach (HttpResponseMessage response in new[] { read, setup })
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("sign_in_factor_expired"));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ResetWhileEnrolling_CannotIssueSessionAfterRevocation(bool passkey)
        {
            await BeginAdminFactorAsync();
            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            User user = await db.Users.SingleAsync();
            user.PasswordResetToken = AuthSessionIssuer.HashRefreshToken(token);
            user.PasswordResetTokenSentAt = DateTime.UtcNow;
            await db.SaveChangesAsync();

            TaskCompletionSource saved = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<bool> resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _notifications!.OnSendEmailAsync = () =>
            {
                saved.TrySetResult();
                return resume.Task;
            };
            Task<HttpResponseMessage> enrollment = passkey ? RegisterKeyAsync() : RegisterTotpAsync();
            try
            {
                await saved.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.CurrentContext.CancellationToken);
                _notifications.OnSendEmailAsync = null;
                using HttpResponseMessage reset = await _client!.PostAsJsonAsync(Auth + "reset-password",
                    new { token, newPassword = "ReplacementPass_234" });
                reset.EnsureSuccessStatusCode();
            }
            finally
            {
                resume.TrySetResult(true);
            }
            using HttpResponseMessage response = await enrollment;
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("sign_in_factor_expired"));
            Assert.That(await db.RefreshTokens.AnyAsync(row => row.RevokedAt == null), Is.False);
        }

        [Test]
        public async Task StaleFirstPasskey_RejectsPasswordChangeBeforeRegistrationTransaction()
        {
            await BeginAdminFactorAsync();
            using HttpRequestMessage registration = await PrepareKeyRegistrationAsync();
            FinishPasskeyRegistrationRequestDto dto = (await registration.Content!.ReadFromJsonAsync<FinishPasskeyRegistrationRequestDto>())!;
            await using AsyncServiceScope signIn = _customFactory!.Services.CreateAsyncScope();
            CottonDbContext db = signIn.ServiceProvider.GetRequiredService<CottonDbContext>();
            User original = await db.Users.SingleAsync();
            await using (AsyncServiceScope reset = _customFactory.Services.CreateAsyncScope())
            {
                CottonDbContext other = reset.ServiceProvider.GetRequiredService<CottonDbContext>();
                (await other.Users.SingleAsync()).PasswordPhc = "changed";
                await other.SaveChangesAsync();
            }
            FinishPasskeyRegistrationRequestHandler handler =
                ActivatorUtilities.CreateInstance<FinishPasskeyRegistrationRequestHandler>(signIn.ServiceProvider);
            FinishPasskeyRegistrationRequest command = new(original.Id, dto, FirstFactorOnly: true);
            await Assert.ThrowsAsync<SignInFactorExpiredException>(() => handler.Handle(command, CancellationToken.None));
            Assert.That(await db.UserPasskeyCredentials.AnyAsync(), Is.False);
            Assert.That(await db.UserRecoveryCodes.AnyAsync(), Is.False);
        }

        [Test]
        public async Task TotpEnrollment_CancellingAnotherAttemptKeepsFirstQrCodeValid()
        {
            await BeginAdminFactorAsync();
            using HttpRequestMessage first = await PrepareTotpRegistrationAsync();
            await BeginSeparateSignInAsync();
            await SetupTotpAsync();
            using HttpResponseMessage cancel = await _client!.DeleteAsync(Factor);
            cancel.EnsureSuccessStatusCode();

            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            Assert.That((await db.Users.SingleAsync()).TotpSecretEncrypted, Is.Null);
            using HttpResponseMessage completed = await _client.SendAsync(first);
            completed.EnsureSuccessStatusCode();
            Assert.That((await completed.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!.RecoveryCodes, Has.Length.EqualTo(10));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task TotpEnrollment_OtherDeviceFinishedFirst_ReportsConflictAndKeepsSignInUsable(bool passkey)
        {
            await BeginAdminFactorAsync();
            using HttpRequestMessage stale = await PrepareTotpRegistrationAsync();
            await BeginSeparateSignInAsync();
            using HttpResponseMessage winner = passkey ? await RegisterKeyAsync() : await RegisterTotpAsync();
            winner.EnsureSuccessStatusCode();
            using HttpResponseMessage conflict = await _client!.SendAsync(stale);
            Assert.That(conflict.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await conflict.Content.ReadAsStringAsync(), Does.Contain("sign_in_factors_changed"));
            using HttpRequestMessage read = new(HttpMethod.Get, Factor);
            CopyAttemptHeaders(stale.Headers, read);
            using HttpResponseMessage current = await _client.SendAsync(read);
            SignInFactorsDto factors = (await current.Content.ReadFromJsonAsync<SignInFactorsDto>())!;
            Assert.That(factors.HasPasskey, Is.EqualTo(passkey));
            Assert.That(factors.HasTotp, Is.EqualTo(!passkey));
            Assert.That(await GetTotpFailedAttemptsAsync("admin"), Is.Zero);
        }

        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public async Task SignIn_ConcurrentFirstFactors_IssuesOneSessionAndLeavesOtherAttemptUsable(bool firstKey, bool secondKey)
        {
            await BeginAdminFactorAsync();
            using HttpRequestMessage first = firstKey ? await PrepareKeyRegistrationAsync() : await PrepareTotpRegistrationAsync();
            await BeginSeparateSignInAsync();
            using HttpRequestMessage second = secondKey ? await PrepareKeyRegistrationAsync() : await PrepareTotpRegistrationAsync();

            HttpClient client = _client!;
            HttpResponseMessage[] results = await Task.WhenAll(client.SendAsync(first), client.SendAsync(second));
            using HttpResponseMessage success = results.Single(response => response.IsSuccessStatusCode);
            using HttpResponseMessage conflict = results.Single(response => !response.IsSuccessStatusCode);
            Assert.That(conflict.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await conflict.Content.ReadAsStringAsync(), Does.Contain("sign_in_factors_changed"));
            Assert.That((await success.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!.RecoveryCodes, Has.Length.EqualTo(10));

            using HttpRequestMessage read = new(HttpMethod.Get, Factor);
            CopyAttemptHeaders(conflict.RequestMessage!.Headers, read);
            using HttpResponseMessage current = await client.SendAsync(read);
            SignInFactorsDto factors = (await current.Content.ReadFromJsonAsync<SignInFactorsDto>())!;
            bool keyWon = success.RequestMessage!.RequestUri!.AbsolutePath.EndsWith("/passkey/register", StringComparison.Ordinal);
            Assert.That(factors.HasPasskey, Is.EqualTo(keyWon));
            Assert.That(factors.HasTotp, Is.EqualTo(!keyWon));
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            Assert.That(await db.UserPasskeyCredentials.CountAsync(), Is.EqualTo(keyWon ? 1 : 0));
            User user = await db.Users.SingleAsync();
            Assert.That(user.TotpSecretEncrypted is not null, Is.EqualTo(!keyWon));
            Assert.That(user.TotpFailedAttempts, Is.Zero);
            Assert.That(await db.UserRecoveryCodes.CountAsync(), Is.EqualTo(10));
        }

        [TestCase("/totp/setup")]
        [TestCase("/passkey/setup")]
        [TestCase("/totp/verify")]
        public async Task SignIn_StaleTabCannotAccessOrCancelTheOtherAccountsAttempt(string operation)
        {
            UseSession(await LoginAsync("admin", "testpassword"));
            HttpClient client = _client!;
            using HttpResponseMessage created = await client.PostAsJsonAsync("/api/v1/users",
                new { username = "member", email = "member@example.test", password = MemberPassword, role = UserRole.User });
            created.EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Authorization = null;
            await RequireTwoFactorAsync();
            await BeginSignInAsync();
            SignInFactorsDto first = (await client.GetFromJsonAsync<SignInFactorsDto>(Factor))!;
            Assert.That(first.Username, Is.EqualTo("admin"));
            using HttpResponseMessage second = await PostLoginAsync("member", MemberPassword, "8.8.8.8");
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Add("Cookie", second.Headers.GetValues("Set-Cookie").Last().Split(';')[0]);

            using HttpResponseMessage stale = await client.PostAsJsonAsync(Factor + operation, new { twoFactorCode = "123456" });
            Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await stale.Content.ReadAsStringAsync(), Does.Contain("sign_in_factor_expired"));
            using HttpResponseMessage staleCancel = await client.DeleteAsync(Factor);
            Assert.That(staleCancel.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(staleCancel.Headers.Contains("Set-Cookie"), Is.False);
            client.DefaultRequestHeaders.Remove(CottonClientHeaders.SignInAttempt);
            using HttpResponseMessage unbound = await client.GetAsync(Factor);
            Assert.That(unbound.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            UseSignInAttempt(second);
            SignInFactorsDto current = (await client.GetFromJsonAsync<SignInFactorsDto>(Factor))!;
            Assert.That(current.Username, Is.EqualTo("member"));
        }

        [Test]
        public async Task UpdatePolicy_RequiresExplicitEnabledValue()
        {
            UseSession(await LoginAsync("admin", "testpassword"));
            await EnrollAdminAsync();
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            SettingsProvider settings = scope.ServiceProvider.GetRequiredService<SettingsProvider>();
            await settings.UpdateSettingsAsync(current => current.AuthenticationPolicy = AuthenticationPolicy.RequireTwoFactor, "http://localhost");

            HttpClient client = _client!;
            using HttpResponseMessage empty = await client.PatchAsJsonAsync(Policy, new { });
            using HttpResponseMessage partial = await client.PatchAsJsonAsync(Policy, new { exemptOpenIdFromTwoFactor = true });
            Assert.That(empty.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(partial.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(settings.GetServerSettings().AuthenticationPolicy, Is.EqualTo(AuthenticationPolicy.RequireTwoFactor));

            using HttpResponseMessage disable = await client.PatchAsJsonAsync(Policy, new { enabled = false });
            disable.EnsureSuccessStatusCode();
            Assert.That(settings.GetServerSettings().AuthenticationPolicy, Is.EqualTo(AuthenticationPolicy.Optional));
        }

        [Test]
        public async Task OpenIdSession_CanEnableTwoFactorExceptOpenId()
        {
            AuthSessionResponseDto original = await LoginAsync("admin", "testpassword");
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            IServiceProvider services = scope.ServiceProvider;
            User user = await services.GetRequiredService<CottonDbContext>().Users.SingleAsync(item => item.Id == original.User.Id);
            IHttpContextAccessor accessor = services.GetRequiredService<IHttpContextAccessor>();
            accessor.HttpContext = new DefaultHttpContext { RequestServices = services };
            accessor.HttpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
            AuthSessionResponseDto openId = await services.GetRequiredService<AuthSessionIssuer>()
                .SignInAsync(user, false, AuthType.OpenIdConnect);
            accessor.HttpContext = null;

            UseSession(openId);
            using HttpResponseMessage strict = await _client!.PatchAsJsonAsync("https://localhost" + Policy,
                new { enabled = true, exemptOpenIdFromTwoFactor = false });
            Assert.That(strict.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await strict.Content.ReadAsStringAsync(), Does.Contain("two_factor_session_required"));

            using HttpResponseMessage exceptOpenId = await _client.PatchAsJsonAsync("https://localhost" + Policy,
                new { enabled = true, exemptOpenIdFromTwoFactor = true });
            exceptOpenId.EnsureSuccessStatusCode();
            Assert.That(services.GetRequiredService<SettingsProvider>().GetServerSettings().AuthenticationPolicy,
                Is.EqualTo(AuthenticationPolicy.RequireTwoFactorExceptOpenId));
        }

        [TestCase(UserRole.User, false)]
        [TestCase(UserRole.User, true)]
        [TestCase(UserRole.Admin, false)]
        [TestCase(UserRole.Admin, true)]
        public async Task Enable_ExistingSessionCanEnroll_NewSignInMustProveItsOwnFactor(UserRole role, bool passkey)
        {
            AuthSessionResponseDto admin = await LoginAsync("admin", "testpassword");
            UseSession(admin);
            HttpClient client = _client!;
            using HttpResponseMessage created = await client.PostAsJsonAsync("/api/v1/users",
                new { username = "member", email = "member@example.test", password = MemberPassword, role });
            created.EnsureSuccessStatusCode();
            AuthSessionResponseDto old = await LoginAsync("member", MemberPassword);
            UseSession(admin);
            string otp = await EnrollAdminAsync();
            using HttpResponseMessage strong = await client.PostAsJsonAsync(Auth + "login",
                new { username = "admin", password = "testpassword", twoFactorCode = otp });
            strong.EnsureSuccessStatusCode();
            UseSession((await strong.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!);
            const string origin = "https://localhost";
            using HttpResponseMessage enable = await client.PatchAsJsonAsync(origin + Policy,
                new { enabled = true, exemptOpenIdFromTwoFactor = false });
            enable.EnsureSuccessStatusCode();
            UseSession(old);
            using HttpResponseMessage gated = await client.GetAsync(Auth + "sessions");
            Assert.That(gated.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await gated.Content.ReadAsStringAsync(), Does.Contain("mfa_setup_required"));
            using HttpResponseMessage refresh = await client.PostAsync(Auth + "refresh?refreshToken=" + Uri.EscapeDataString(old.RefreshToken!), null);
            refresh.EnsureSuccessStatusCode();

            client.DefaultRequestHeaders.Authorization = null;
            using HttpResponseMessage challenge = await client.PostAsJsonAsync(Auth + "login", new { username = "member", password = MemberPassword });
            Assert.That(challenge.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await challenge.Content.ReadAsStringAsync(), Does.Contain("sign_in_factor_required"));
            UseSignInAttempt(challenge);
            SignInFactorsDto factors = (await client.GetFromJsonAsync<SignInFactorsDto>(Factor))!;
            Assert.That(factors.HasTotp || factors.HasPasskey, Is.False);
            using HttpResponseMessage completed = passkey ? await RegisterKeyAsync(origin) : await RegisterTotpAsync();
            completed.EnsureSuccessStatusCode();
            AuthSessionResponseDto result = (await completed.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!;
            Assert.That(result.User.Id, Is.EqualTo(old.User.Id));
            Assert.That(result.RecoveryCodes, Has.Length.EqualTo(10));
            client.DefaultRequestHeaders.Remove("Cookie");
            UseSession(old);
            using HttpResponseMessage allowed = await client.GetAsync(Auth + "sessions");
            allowed.EnsureSuccessStatusCode();
            using HttpResponseMessage weakEnrollment = await client.PostAsync(Auth + "totp/setup", null);
            Assert.That(weakEnrollment.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            UseSession(admin);
            using HttpResponseMessage diagnostic = await client.GetAsync("/api/v1/server/security/status");
            diagnostic.EnsureSuccessStatusCode();
        }

        [Test]
        public async Task SignIn_UnknownPasskeyKeepsEnrolledKeyAvailable()
        {
            await BeginAdminFactorAsync();
            using HttpResponseMessage registration = await RegisterKeyAsync();
            registration.EnsureSuccessStatusCode();
            await BeginSeparateSignInAsync();
            HttpClient client = _client!;
            using HttpResponseMessage start = await client.PostAsync(Factor + "/passkey/options", null);
            start.EnsureSuccessStatusCode();
            PasskeyAssertionOptionsResponseDto options = (await start.Content.ReadFromJsonAsync<PasskeyAssertionOptionsResponseDto>())!;
            using PasskeyTestAuthenticator unknown = new();
            using HttpResponseMessage response = await client.PostAsJsonAsync(Factor + "/passkey/verify",
                new FinishPasskeyAssertionRequestDto { RequestId = options.RequestId, Credential = unknown.Assert(options.Options, null) });

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            SignInFactorsDto current = (await client.GetFromJsonAsync<SignInFactorsDto>(Factor))!;
            Assert.That(current.HasPasskey, Is.True);
        }

        [Test]
        public async Task SignIn_LastPasskeyRemoved_RefreshesOptionsWithoutLosingAttempt()
        {
            await BeginAdminFactorAsync();
            using PasskeyTestAuthenticator authenticator = new();
            using HttpRequestMessage register = await PrepareKeyRegistrationAsync(authenticator);
            HttpClient client = _client!;
            using HttpResponseMessage registration = await client.SendAsync(register);
            registration.EnsureSuccessStatusCode();
            AuthSessionResponseDto owner = (await registration.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!;
            await BeginSeparateSignInAsync();
            using HttpResponseMessage before = await client.PostAsync(Factor + "/passkey/options", null);
            before.EnsureSuccessStatusCode();
            PasskeyAssertionOptionsResponseDto options = (await before.Content.ReadFromJsonAsync<PasskeyAssertionOptionsResponseDto>())!;
            Assert.That(options.Options.GetProperty("allowCredentials").GetArrayLength(), Is.EqualTo(1));
            FinishPasskeyAssertionRequestDto assertion = new()
            {
                RequestId = options.RequestId,
                Credential = authenticator.Assert(options.Options, null),
            };

            UseSession(owner);
            Guid keyId = await DbContext.UserPasskeyCredentials.Select(key => key.Id).SingleAsync();
            using HttpResponseMessage deleted = await client.DeleteAsync(Auth + "passkeys/" + keyId);
            deleted.EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Authorization = null;

            using HttpResponseMessage conflict = await client.PostAsync(Factor + "/passkey/options", null);
            Assert.That(conflict.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await conflict.Content.ReadAsStringAsync(), Does.Contain("sign_in_factors_changed"));
            using HttpResponseMessage verify = await client.PostAsJsonAsync(Factor + "/passkey/verify", assertion);
            Assert.That(verify.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await verify.Content.ReadAsStringAsync(), Does.Contain("sign_in_factors_changed"));
            SignInFactorsDto current = (await client.GetFromJsonAsync<SignInFactorsDto>(Factor))!;
            Assert.That(current.HasPasskey, Is.False);
            using HttpResponseMessage setup = await client.PostAsync(Factor + "/totp/setup", null);
            setup.EnsureSuccessStatusCode();
            Assert.That(await DbContext.UserRecoveryCodes.AnyAsync(), Is.False);
        }

        [Test]
        public async Task RemovingLastPasskey_RevokesPendingTotpSetup()
        {
            await BeginAdminFactorAsync();
            using HttpResponseMessage registration = await RegisterKeyAsync();
            registration.EnsureSuccessStatusCode();
            UseSession((await registration.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!);
            HttpClient client = _client!;
            using HttpResponseMessage setup = await client.PostAsync(Auth + "totp/setup", null);
            setup.EnsureSuccessStatusCode();
            TotpSetup stale = (await setup.Content.ReadFromJsonAsync<TotpSetup>())!;
            Guid keyId = await DbContext.UserPasskeyCredentials.Select(key => key.Id).SingleAsync();
            using HttpResponseMessage deleted = await client.DeleteAsync(Auth + "passkeys/" + keyId);
            deleted.EnsureSuccessStatusCode();

            string otp = new Totp(Base32Encoding.ToBytes(stale.SecretBase32)).ComputeTotp();
            using HttpResponseMessage confirm = await client.PostAsJsonAsync(Auth + "totp/confirm", new { twoFactorCode = otp });
            Assert.That(confirm.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await confirm.Content.ReadAsStringAsync(), Does.Contain("sign_in_factors_changed"));
            Assert.That(await DbContext.UserRecoveryCodes.AnyAsync(), Is.False);
            await EnrollAdminAsync();
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task AdditionalEnrollment_RejectsProofRevokedWhileWaiting(bool passkey)
        {
            await BeginAdminFactorAsync();
            using HttpResponseMessage registration = await RegisterKeyAsync();
            registration.EnsureSuccessStatusCode();
            AuthSessionResponseDto owner = (await registration.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!;
            UseSession(owner);
            Guid userId = owner.User.Id;
            string sid = ReadSessionId(owner.AccessToken);
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            IServiceProvider services = scope.ServiceProvider;
            RecentFactorProof proof = services.GetRequiredService<RecentFactorProof>();
            UserFactors factors = services.GetRequiredService<UserFactors>();
            CancellationToken ct = TestContext.CurrentContext.CancellationToken;

            async Task<T> RevokeWhileQueuedAsync<T>(Func<Task<T>> start)
            {
                Task<T> pending;
                await using (IAsyncDisposable lease = await factors.EnterAsync(userId, ct))
                {
                    Assert.That(proof.Has(userId, sid), Is.True);
                    pending = start();
                    Assert.That(pending.IsCompleted, Is.False);
                    proof.Invalidate(userId);
                }
                return await pending;
            }

            if (passkey)
            {
                using HttpResponseMessage options = await _client!.PostAsJsonAsync(Auth + "passkeys/registration/options", new { label = "Second" });
                options.EnsureSuccessStatusCode();
                PasskeyRegistrationOptionsResponseDto start = (await options.Content.ReadFromJsonAsync<PasskeyRegistrationOptionsResponseDto>())!;
                using PasskeyTestAuthenticator authenticator = new();
                FinishPasskeyRegistrationRequest command = new(userId, new()
                {
                    RequestId = start.RequestId,
                    Credential = authenticator.Register(start.Options)
                }, SessionId: sid);
                FinishPasskeyRegistrationRequestHandler handler = ActivatorUtilities.CreateInstance<FinishPasskeyRegistrationRequestHandler>(services);
                ActionResult<PasskeyCredentialDto> result = await RevokeWhileQueuedAsync(() => handler.Handle(command, ct));
                Assert.That(result.Result, Is.TypeOf<ApiProblemResult>());
                Assert.That(await DbContext.UserPasskeyCredentials.CountAsync(), Is.EqualTo(1));
                proof.Prepare(userId, sid)();
                ActionResult<PasskeyCredentialDto> retry = await handler.Handle(command, ct);
                Assert.That(retry.Value, Is.Not.Null);
            }
            else
            {
                using HttpResponseMessage setup = await _client!.PostAsync(Auth + "totp/setup", null);
                setup.EnsureSuccessStatusCode();
                string secret = (await setup.Content.ReadFromJsonAsync<TotpSetup>())!.SecretBase32;
                string otp = new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp();
                ConfirmTotpRequest command = new(new(userId, $"session:{sid}"), otp, IPAddress.Loopback, "test", SessionId: sid);
                ConfirmTotpRequestHandler handler = ActivatorUtilities.CreateInstance<ConfirmTotpRequestHandler>(services);
                TotpOperationResult result = await RevokeWhileQueuedAsync(() => handler.Handle(command, ct));
                Assert.That(result.Status, Is.EqualTo(TotpOperationStatus.RecentFactorRequired));
            }
            CottonDbContext db = services.GetRequiredService<CottonDbContext>();
            Assert.That(await db.UserPasskeyCredentials.CountAsync(), Is.EqualTo(passkey ? 2 : 1));
            Assert.That(await db.Users.AnyAsync(user => user.IsTotpEnabled), Is.False);
        }

        [Test]
        public async Task ConcurrentPasskeyDeletes_KeepOneKeyAndRejectRevokedProof()
        {
            await BeginAdminFactorAsync();
            using HttpResponseMessage registration = await RegisterKeyAsync();
            registration.EnsureSuccessStatusCode();
            AuthSessionResponseDto owner = (await registration.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!;
            UseSession(owner);
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            Guid firstId = await db.UserPasskeyCredentials.Select(key => key.Id).SingleAsync();
            UserPasskeyCredential other = new()
            {
                UserId = owner.User.Id,
                CredentialId = [1],
                PublicKey = [2],
                UserHandle = owner.User.Id.ToByteArray(),
            };
            db.UserPasskeyCredentials.Add(other);
            await db.SaveChangesAsync();

            string sid = ReadSessionId(owner.AccessToken);
            await using AsyncServiceScope secondScope = _customFactory.Services.CreateAsyncScope();
            DeletePasskeyRequestHandler first = ActivatorUtilities.CreateInstance<DeletePasskeyRequestHandler>(scope.ServiceProvider);
            DeletePasskeyRequestHandler second = ActivatorUtilities.CreateInstance<DeletePasskeyRequestHandler>(secondScope.ServiceProvider);
            CancellationToken ct = TestContext.CurrentContext.CancellationToken;
            Task<ActionResult>? queued = null;
            db.SavingChanges += (_, _) =>
            {
                queued = second.Handle(new(owner.User.Id, firstId, sid), ct);
                Assert.That(queued.IsCompleted, Is.False);
            };
            Assert.That(await first.Handle(new(owner.User.Id, other.Id, sid), ct), Is.TypeOf<OkResult>());
            Assert.That(queued, Is.Not.Null);
            Assert.That(await queued!, Is.TypeOf<ApiProblemResult>());
            Assert.That(await db.UserPasskeyCredentials.Select(key => key.Id).SingleAsync(), Is.EqualTo(firstId));
            Assert.That(await db.UserRecoveryCodes.AnyAsync(), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task FirstEnrollment_RejectsBothSetupRoutesAfterEitherFactorIsEnabled(bool passkey)
        {
            await BeginAdminFactorAsync();
            using HttpResponseMessage registration = passkey ? await RegisterKeyAsync() : await RegisterTotpAsync();
            registration.EnsureSuccessStatusCode();
            HttpClient client = _client!;
            client.DefaultRequestHeaders.Remove("Cookie");
            await BeginSignInAsync();
            SignInFactorsDto factors = (await client.GetFromJsonAsync<SignInFactorsDto>(Factor))!;
            Assert.That(factors.HasPasskey, Is.EqualTo(passkey));
            Assert.That(factors.HasTotp, Is.EqualTo(!passkey));
            using HttpResponseMessage totpSetup = await client.PostAsync(Factor + "/totp/setup", null);
            using HttpResponseMessage keySetup = await client.PostAsync(Factor + "/passkey/setup", null);
            foreach (HttpResponseMessage result in new[] { totpSetup, keySetup })
            {
                Assert.That(result.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
                Assert.That(await result.Content.ReadAsStringAsync(), Does.Contain("sign_in_factors_changed"));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task CancelDuringFirstEnrollment_WaitsForRecoveryCodes(bool passkey)
        {
            string cookie = await BeginAdminFactorAsync();
            TaskCompletionSource saved = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<bool> resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _notifications!.OnSendEmailAsync = () =>
            {
                saved.TrySetResult();
                return resume.Task;
            };
            Task<HttpResponseMessage> registration = passkey ? RegisterKeyAsync() : RegisterTotpAsync();
            CancellationToken ct = TestContext.CurrentContext.CancellationToken;
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            IHttpContextAccessor accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            DefaultHttpContext cancellation = new() { RequestServices = scope.ServiceProvider };
            cancellation.Request.Headers.Cookie = cookie;
            accessor.HttpContext = cancellation;
            try
            {
                await saved.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
                SignInFactorChallenge challenge = scope.ServiceProvider.GetRequiredService<SignInFactorChallenge>();
                Task cancel = challenge.CancelAsync(ct);
                Assert.That(cancel.IsCompleted, Is.False);
                resume.SetResult(true);
                using HttpResponseMessage response = await registration;
                response.EnsureSuccessStatusCode();
                AuthSessionResponseDto session = (await response.Content.ReadFromJsonAsync<AuthSessionResponseDto>(ct))!;
                Assert.That(session.RecoveryCodes, Has.Length.EqualTo(10));
                await cancel;
            }
            finally
            {
                resume.TrySetResult(true);
                accessor.HttpContext = null;
            }
        }

        [Test]
        public async Task CancelBeforeFirstEnrollment_DoesNotSaveFactorOrIssueCodes()
        {
            await BeginAdminFactorAsync();
            Totp totp = await SetupTotpAsync();
            using HttpResponseMessage cancel = await _client!.DeleteAsync(Factor);
            cancel.EnsureSuccessStatusCode();
            using HttpResponseMessage late = await _client.PostAsJsonAsync(Factor + "/totp/verify", new { twoFactorCode = totp.ComputeTotp() });
            Assert.That(late.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            Assert.That((await db.Users.SingleAsync()).IsTotpEnabled, Is.False);
            Assert.That(await db.UserRecoveryCodes.AnyAsync(), Is.False);
        }

        [Test]
        public async Task MissingTotpSetup_AllowsStartingSetupOnTheSameSignIn()
        {
            await BeginAdminFactorAsync();
            using HttpResponseMessage missing = await _client!.PostAsJsonAsync(Factor + "/totp/verify", new { twoFactorCode = "123456" });
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await missing.Content.ReadAsStringAsync(), Does.Contain("totp_setup_required"));
            using HttpResponseMessage enrolled = await RegisterTotpAsync();
            enrolled.EnsureSuccessStatusCode();
        }

        [Test]
        public async Task InvalidEnrollmentCode_AllowsRetryOnTheSameSignIn()
        {
            await BeginAdminFactorAsync();
            Totp totp = await SetupTotpAsync();
            using HttpResponseMessage invalid = await _client!.PostAsJsonAsync(Factor + "/totp/verify", new { twoFactorCode = "abcdef" });
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await invalid.Content.ReadAsStringAsync(), Does.Contain("invalid_totp"));
            using HttpResponseMessage retry = await _client!.PostAsJsonAsync(Factor + "/totp/verify", new { twoFactorCode = totp.ComputeTotp() });
            retry.EnsureSuccessStatusCode();
            Assert.That((await retry.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!.RecoveryCodes, Has.Length.EqualTo(10));
        }

        private async Task<string> BeginAdminFactorAsync()
        {
            await LoginAsync("admin", "testpassword");
            await RequireTwoFactorAsync();
            return await BeginSignInAsync();
        }

        private async Task RequireTwoFactorAsync()
        {
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            SettingsProvider settings = scope.ServiceProvider.GetRequiredService<SettingsProvider>();
            await settings.UpdateSettingsAsync(current => current.AuthenticationPolicy = AuthenticationPolicy.RequireTwoFactor, "http://localhost");
        }

        private async Task BeginSeparateSignInAsync()
        {
            _client!.DefaultRequestHeaders.Remove("Cookie");
            _client.DefaultRequestHeaders.Remove(CottonClientHeaders.SignInAttempt);
            await BeginSignInAsync();
        }

        private async Task<string> BeginSignInAsync()
        {
            using HttpResponseMessage challenge = await PostLoginAsync("admin", "testpassword", "8.8.8.8");
            Assert.That(challenge.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            return UseSignInAttempt(challenge);
        }

        [TestCase(AuthenticationPolicy.RequireHardwareKey, false)]
        [TestCase(AuthenticationPolicy.RequireHardwareKey, true)]
        [TestCase((AuthenticationPolicy)99, false)]
        public async Task UnsupportedPolicy_DeniesAccessEvenWithEnrolledFactor(AuthenticationPolicy policy, bool passkey)
        {
            await BeginAdminFactorAsync();
            using HttpResponseMessage registration = passkey ? await RegisterKeyAsync() : await RegisterTotpAsync();
            registration.EnsureSuccessStatusCode();
            UseSession((await registration.Content.ReadFromJsonAsync<AuthSessionResponseDto>())!);
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            SettingsProvider settings = scope.ServiceProvider.GetRequiredService<SettingsProvider>();
            await settings.UpdateSettingsAsync(current => current.AuthenticationPolicy = policy, "http://localhost");

            using HttpResponseMessage status = await _client!.GetAsync(Auth + "factor-status");
            Assert.That(status.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await status.Content.ReadAsStringAsync(), Does.Contain("unsupported_authentication_policy"));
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
            CancellationToken ct = TestContext.CurrentContext.CancellationToken;
            SignInFactorChallenge challenge = scope.ServiceProvider.GetRequiredService<SignInFactorChallenge>();
            Assert.That(await challenge.BeginIfRequiredAsync(member, AuthType.OpenIdConnect, false, "/", ct) is not null, Is.EqualTo(openIdRequiresFactor));
            Assert.That(await challenge.BeginIfRequiredAsync(member, AuthType.Credentials, false, "/", ct) is not null, Is.EqualTo(passwordRequiresFactor));
            string? attempt = await challenge.BeginIfRequiredAsync(member, AuthType.OpenIdConnect, false, "/login/recover?from=%2Foauth%2Fapp-code%2F123", ct);
            Assert.That(attempt, Is.Not.Null);
            HttpContext http = accessor.HttpContext;
            http.Request.Headers.Cookie = http.Response.Headers.SetCookie.Last()!.Split(';')[0];
            http.Request.Headers[CottonClientHeaders.SignInAttempt] = attempt;
            Assert.That(challenge.GetCurrentAttempt()?.ReturnUrl, Is.EqualTo("/oauth/app-code/123"));
            AuthSessionIssuer issuer = scope.ServiceProvider.GetRequiredService<AuthSessionIssuer>();
            AuthSessionResponseDto oidc = await issuer.SignInAsync(member, false, AuthType.OpenIdConnect);
            accessor.HttpContext = null;

            UseSession(password);
            using HttpResponseMessage passwordStatus = await _client!.GetAsync(Auth + "factor-status");
            Assert.That(passwordStatus.StatusCode, Is.EqualTo(passwordRequiresFactor ? HttpStatusCode.Forbidden : HttpStatusCode.NoContent));
            UseSession(oidc);
            using HttpResponseMessage oidcStatus = await _client.GetAsync(Auth + "factor-status");
            Assert.That(oidcStatus.StatusCode, Is.EqualTo(openIdRequiresFactor ? HttpStatusCode.Forbidden : HttpStatusCode.NoContent));
        }

        [Test]
        public async Task SessionVerification_RequiresAnEnrolledAuthenticator()
        {
            UseSession(await LoginAsync("admin", "testpassword"));
            using HttpResponseMessage missing = await _client!.PostAsJsonAsync(Auth + "totp/verify", new { twoFactorCode = "123456" });
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        }

        [TestCase(AuthenticationPolicy.Optional)]
        [TestCase(AuthenticationPolicy.RequireTwoFactorExceptOpenId)]
        public async Task OpenIdSession_CanProveEnrolledTotpForSensitiveChangesOnlyInThatSession(AuthenticationPolicy policy)
        {
            AuthSessionResponseDto original = await LoginAsync("admin", "testpassword");
            UseSession(original);
            HttpClient client = _client!;
            string otp = await EnrollAdminAsync();
            await using AsyncServiceScope scope = _customFactory!.Services.CreateAsyncScope();
            IServiceProvider services = scope.ServiceProvider;
            await services.GetRequiredService<SettingsProvider>().UpdateSettingsAsync(
                current => current.AuthenticationPolicy = policy, "https://localhost");
            User user = await services.GetRequiredService<CottonDbContext>().Users.SingleAsync(u => u.Id == original.User.Id);
            IHttpContextAccessor accessor = services.GetRequiredService<IHttpContextAccessor>();
            accessor.HttpContext = new DefaultHttpContext { RequestServices = services };
            accessor.HttpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
            AuthSessionResponseDto oidc = await services.GetRequiredService<AuthSessionIssuer>()
                .SignInAsync(user, false, AuthType.OpenIdConnect);
            accessor.HttpContext = null;
            UseSession(oidc);

            const string options = Auth + "passkeys/registration/options";
            const string codes = Auth + "recovery-codes";
            using HttpResponseMessage blocked = await client.PostAsJsonAsync(options, new { });
            Assert.That(blocked.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await blocked.Content.ReadAsStringAsync(), Does.Contain("recent_factor_required"));
            using HttpResponseMessage before = await client.PostAsync(codes, null);
            Assert.That(before.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await before.Content.ReadAsStringAsync(), Does.Contain("recent_factor_required"));
            using HttpResponseMessage wrong = await client.PostAsJsonAsync(Auth + "totp/verify", new { twoFactorCode = "invalid" });
            Assert.That(wrong.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await wrong.Content.ReadAsStringAsync(), Does.Contain("invalid_totp"));
            using HttpResponseMessage stillBlocked = await client.PostAsync(codes, null);
            Assert.That(stillBlocked.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await stillBlocked.Content.ReadAsStringAsync(), Does.Contain("recent_factor_required"));

            using HttpResponseMessage verified = await client.PostAsJsonAsync(Auth + "totp/verify", new { twoFactorCode = otp });
            Assert.That(verified.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            using HttpResponseMessage start = await client.PostAsJsonAsync(options, new { });
            start.EnsureSuccessStatusCode();
            using HttpResponseMessage replaced = await client.PostAsync(codes, null);
            replaced.EnsureSuccessStatusCode();
            UseSession(original);
            using HttpResponseMessage other = await client.PostAsync(codes, null);
            Assert.That(other.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await other.Content.ReadAsStringAsync(), Does.Contain("recent_factor_required"));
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

        private async Task<HttpResponseMessage> RegisterKeyAsync(string origin = PasskeyTestAuthenticator.Origin)
        {
            using PasskeyTestAuthenticator authenticator = new();
            using HttpRequestMessage request = await PrepareKeyRegistrationAsync(authenticator, origin);
            return await _client!.SendAsync(request);
        }

        private async Task<HttpRequestMessage> PrepareKeyRegistrationAsync()
        {
            using PasskeyTestAuthenticator authenticator = new();
            return await PrepareKeyRegistrationAsync(authenticator);
        }

        private async Task<HttpRequestMessage> PrepareKeyRegistrationAsync(PasskeyTestAuthenticator authenticator,
            string origin = PasskeyTestAuthenticator.Origin)
        {
            using HttpResponseMessage options = await _client!.PostAsync(Factor + "/passkey/setup", null);
            options.EnsureSuccessStatusCode();
            PasskeyRegistrationOptionsResponseDto start = (await options.Content.ReadFromJsonAsync<PasskeyRegistrationOptionsResponseDto>())!;
            HttpRequestMessage request = new(HttpMethod.Post, Factor + "/passkey/register")
            {
                Content = JsonContent.Create(new { start.RequestId, credential = authenticator.Register(start.Options, origin) })
            };
            CopyAttemptHeaders(options.RequestMessage!.Headers, request);
            return request;
        }

        private static void CopyAttemptHeaders(HttpRequestHeaders source, HttpRequestMessage target)
        {
            target.Headers.Add("Cookie", source.GetValues("Cookie"));
            target.Headers.Add(CottonClientHeaders.SignInAttempt, source.GetValues(CottonClientHeaders.SignInAttempt));
        }

        private async Task<HttpRequestMessage> PrepareTotpRegistrationAsync()
        {
            Totp totp = await SetupTotpAsync();
            HttpRequestMessage request = new(HttpMethod.Post, Factor + "/totp/verify")
            {
                Content = JsonContent.Create(new { twoFactorCode = totp.ComputeTotp() })
            };
            CopyAttemptHeaders(_client!.DefaultRequestHeaders, request);
            return request;
        }

        private async Task<HttpResponseMessage> RegisterTotpAsync()
        {
            Totp totp = await SetupTotpAsync();
            return await _client!.PostAsJsonAsync(Factor + "/totp/verify", new { twoFactorCode = totp.ComputeTotp() });
        }

        private async Task<Totp> SetupTotpAsync()
        {
            using HttpResponseMessage options = await _client!.PostAsync(Factor + "/totp/setup", null);
            options.EnsureSuccessStatusCode();
            TotpSetup setup = (await options.Content.ReadFromJsonAsync<TotpSetup>())!;
            return new Totp(Base32Encoding.ToBytes(setup.SecretBase32));
        }
    }
}
