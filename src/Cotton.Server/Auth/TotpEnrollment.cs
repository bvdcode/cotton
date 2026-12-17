// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Server.Models;
using EasyExtensions;
using Microsoft.Extensions.Caching.Memory;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace Cotton.Server.Auth
{
    public record TotpEnrollment(Guid UserId, string Scope)
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
        private static readonly Lock Gate = new();

        internal static TotpEnrollment ForSignIn(Guid userId, string attemptId) => new(userId, $"sign-in:{attemptId}");

        internal static TotpEnrollment ForSession(ClaimsPrincipal principal)
        {
            string sessionId = principal.FindFirstValue(JwtRegisteredClaimNames.Sid)
                ?? principal.FindFirstValue(ClaimTypes.Sid)
                ?? throw new InvalidOperationException("A session is required for TOTP enrollment.");
            return new(principal.GetUserId(), $"session:{sessionId}");
        }

        internal TotpSetup Begin(IMemoryCache cache, Func<TotpSetup> create)
        {
            lock (Gate)
            {
                return cache.GetOrCreate(this, entry =>
                {
                    entry.AbsoluteExpirationRelativeToNow = Lifetime;
                    return create();
                })!;
            }
        }

        internal TotpSetup? Read(IMemoryCache cache) => cache.Get<TotpSetup>(this);

        internal void Clear(IMemoryCache cache) => cache.Remove(this);
    }
}
