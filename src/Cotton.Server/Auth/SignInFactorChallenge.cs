// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Concurrency;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Models.Enums;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Memory;
using System.Security.Cryptography;

namespace Cotton.Server.Auth
{
    public class SignInFactorChallenge(SettingsProvider settings, IHttpContextAccessor accessor, IMemoryCache cache,
        CottonDbContext database, IDatabaseIntegrityVerifier integrity)
    {
        internal const string ExpiredMessage = "Sign-in expired. Sign in again.";
        private const string CookieName = "__Host-Cotton.Factor";
        private static readonly KeyedAsyncGate<string> Operations = new(StringComparer.Ordinal);
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
        private HttpContext Context => accessor.HttpContext ?? throw new InvalidOperationException("A sign-in request is required.");

        public async Task<string?> BeginIfRequiredAsync(User user, AuthType method, bool trustDevice, string returnUrl,
            CancellationToken ct)
        {
            await CancelAsync(ct);
            AuthenticationPolicy policy = settings.GetServerSettings().AuthenticationPolicy;
            string? recoveryDestination = method == AuthType.OpenIdConnect ? OidcProtocol.GetRecoveryDestination(returnUrl) : null;
            if (recoveryDestination is null && (policy == AuthenticationPolicy.Optional
                || (method == AuthType.OpenIdConnect && policy == AuthenticationPolicy.RequireTwoFactorExceptOpenId)))
            {
                return null;
            }
            string id = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            string attemptId = Guid.NewGuid().ToString("N");
            cache.Set((typeof(PendingFactorSignIn), id),
                new PendingFactorSignIn(attemptId, user.Id, user.PasswordPhc, trustDevice, recoveryDestination ?? returnUrl), Lifetime);
            if (method == AuthType.Credentials)
            {
                Context.Response.Headers[CottonClientHeaders.SignInAttempt] = attemptId;
            }
            Context.Response.Cookies.Append(CookieName, id, new CookieOptions
            {
                HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = Lifetime
            });
            return attemptId;
        }

        internal PendingFactorSignIn? GetCurrentAttempt()
        {
            HttpRequest request = Context.Request;
            if (request.Cookies[CookieName] is string id
                && cache.TryGetValue((typeof(PendingFactorSignIn), id), out PendingFactorSignIn? pending)
                && pending is not null && request.Headers[CottonClientHeaders.SignInAttempt] == pending.AttemptId)
            {
                return pending;
            }
            return null;
        }

        internal async Task<(PendingFactorSignIn Challenge, User User)> ReadAsync(CancellationToken ct) =>
            await TryReadAsync(ct) ?? throw new BadRequestException(ExpiredMessage);

        internal async Task<(PendingFactorSignIn Challenge, User User)?> TryReadAsync(CancellationToken ct)
        {
            if (GetCurrentAttempt() is not { } pending)
            {
                return null;
            }
            User? user = await database.Users.FindAsync([pending.UserId], ct);
            if (user is null || user.PasswordPhc != pending.PasswordHash)
            {
                return null;
            }
            integrity.RequireValid(database, user, "auth.sign-in-factor");
            return (pending, user);
        }

        internal async ValueTask<IAsyncDisposable?> EnterCompletionAsync(CancellationToken ct)
        {
            if (Context.Request.Cookies[CookieName] is not string id)
            {
                return null;
            }
            return await Operations.EnterAsync(id, ct);
        }

        public async Task CancelAsync(CancellationToken ct)
        {
            await using IAsyncDisposable? lease = await EnterCompletionAsync(ct);
            Finish();
        }

        internal void Finish()
        {
            if (Context.Request.Cookies[CookieName] is string id)
            {
                cache.Remove((typeof(PendingFactorSignIn), id));
                Context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/", Secure = true });
            }
        }
    }
}
