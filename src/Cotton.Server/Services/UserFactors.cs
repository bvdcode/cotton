// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Services.DatabaseIntegrity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Cotton.Server.Services
{
    public class UserFactors(IMemoryCache cache)
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
        private readonly KeyedAsyncGate<Guid> _operations = new();

        internal ValueTask<IAsyncDisposable> EnterAsync(Guid userId, CancellationToken ct) =>
            _operations.EnterAsync(userId, ct);

        public async Task<bool> IsConfiguredAsync(Guid userId, CottonDbContext database,
            IDatabaseIntegrityVerifier integrity, CancellationToken cancellationToken)
        {
            (Type, Guid) key = (typeof(UserFactors), userId);
            if (cache.TryGetValue(key, out bool configured))
            {
                return configured;
            }

            await using IAsyncDisposable load = await EnterAsync(userId, cancellationToken);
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

        // Invalidate while holding the account gate, before other requests can reload the cache.
        internal void InvalidateEnrollment(Guid userId) => cache.Remove((typeof(UserFactors), userId));

        internal static async Task<User?> LoadCurrentUserAsync(CottonDbContext db, Guid userId, CancellationToken ct)
        {
            User? tracked = db.Users.Local.FirstOrDefault(user => user.Id == userId);
            if (tracked is null)
            {
                return await db.Users.FindAsync([userId], ct);
            }

            string passwordHash = tracked.PasswordPhc;
            await db.Entry(tracked).ReloadAsync(ct);
            return db.Entry(tracked).State == EntityState.Detached || tracked.PasswordPhc != passwordHash
                ? null
                : tracked;
        }
    }
}
