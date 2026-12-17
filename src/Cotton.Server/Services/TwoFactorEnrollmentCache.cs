// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Concurrency;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Services.DatabaseIntegrity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Cotton.Server.Services
{
    public class TwoFactorEnrollmentCache(IMemoryCache cache)
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
        private readonly KeyedAsyncGate<Guid> _loads = new();

        public async Task<bool> IsConfiguredAsync(Guid userId, CottonDbContext database,
            IDatabaseIntegrityVerifier integrity, CancellationToken cancellationToken)
        {
            (Type, Guid) key = (typeof(TwoFactorEnrollmentCache), userId);
            if (cache.TryGetValue(key, out bool configured))
            {
                return configured;
            }

            await using IAsyncDisposable load = await _loads.EnterAsync(userId, cancellationToken);
            if (cache.TryGetValue(key, out configured))
            {
                return configured;
            }

            User? user = await database.Users.SingleOrDefaultAsync(item => item.Id == userId, cancellationToken);
            if (user is not null)
            {
                integrity.RequireValid(database, user, "auth.two-factor-enrollment");
                configured = user.IsTotpEnabled && user.TotpSecretEncrypted is not null;
                if (!configured)
                {
                    UserPasskeyCredential? passkey = await database.UserPasskeyCredentials
                        .Where(item => item.UserId == userId).OrderBy(item => item.Id).FirstOrDefaultAsync(cancellationToken);
                    if (passkey is not null)
                    {
                        integrity.RequireValid(database, passkey, "auth.two-factor-enrollment");
                        configured = true;
                    }
                }
            }

            cache.Set(key, configured, Lifetime);
            return configured;
        }

        public async ValueTask InvalidateAsync(Guid userId)
        {
            await using IAsyncDisposable load = await _loads.EnterAsync(userId, CancellationToken.None);
            cache.Remove((typeof(TwoFactorEnrollmentCache), userId));
        }
    }
}
