// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;

namespace Cotton.Server.Services
{
    public class RecentFactorProof(IMemoryCache cache)
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
        private readonly Lock _gate = new();

        public void Record(Guid userId, string sessionId)
        {
            lock (_gate)
            {
                CancellationTokenSource group = cache.GetOrCreate((typeof(RecentFactorProof), userId), entry =>
                {
                    entry.SlidingExpiration = Lifetime;
                    return new CancellationTokenSource();
                })!;
                cache.Set((group, sessionId), true, new MemoryCacheEntryOptions()
                    .SetAbsoluteExpiration(Lifetime)
                    .AddExpirationToken(new CancellationChangeToken(group.Token)));
            }
        }

        public bool Has(Guid userId, string? sessionId) =>
            sessionId is not null
            && cache.TryGetValue((typeof(RecentFactorProof), userId), out CancellationTokenSource? group)
            && group is not null && cache.TryGetValue((group, sessionId), out _);

        public void Invalidate(Guid userId)
        {
            lock (_gate)
            {
                (Type, Guid) key = (typeof(RecentFactorProof), userId);
                if (cache.TryGetValue(key, out CancellationTokenSource? group) && group is not null)
                {
                    cache.Remove(key);
                    group.Cancel();
                    group.Dispose();
                }
            }
        }
    }
}
