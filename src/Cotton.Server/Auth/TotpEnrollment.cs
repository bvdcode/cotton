// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Concurrency;
using Cotton.Server.Models;
using EasyExtensions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace Cotton.Server.Auth
{
    public record TotpEnrollment(Guid UserId, string Scope)
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
        private static readonly KeyedAsyncGate<Guid> Operations = new();

        internal static ValueTask<IAsyncDisposable> EnterAsync(Guid userId, CancellationToken ct) =>
            Operations.EnterAsync(userId, ct);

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
            if (Read(cache) is { } current)
            {
                return current;
            }

            TotpSetup setup = create();
            cache.Set((this, typeof(TotpSetup)), setup, PendingOptions(cache, UserId));
            cache.Set(this, true, Lifetime);
            return setup;
        }

        internal bool HasStarted(IMemoryCache cache) => cache.TryGetValue(this, out _);

        internal TotpSetup? Read(IMemoryCache cache) => cache.Get<TotpSetup>((this, typeof(TotpSetup)));

        internal void Clear(IMemoryCache cache)
        {
            cache.Remove((this, typeof(TotpSetup)));
            cache.Remove(this);
        }

        internal static MemoryCacheEntryOptions PendingOptions(IMemoryCache cache, Guid userId)
        {
            CancellationTokenSource group = cache.GetOrCreate((typeof(TotpEnrollment), userId), entry =>
            {
                entry.SlidingExpiration = Lifetime;
                return new CancellationTokenSource();
            })!;
            return new MemoryCacheEntryOptions()
                .SetAbsoluteExpiration(Lifetime)
                .AddExpirationToken(new CancellationChangeToken(group.Token));
        }

        internal static void InvalidateAll(IMemoryCache cache, Guid userId)
        {
            (Type, Guid) key = (typeof(TotpEnrollment), userId);
            if (cache.TryGetValue(key, out CancellationTokenSource? group) && group is not null)
            {
                cache.Remove(key);
                group.Cancel();
                group.Dispose();
            }
        }
    }
}
