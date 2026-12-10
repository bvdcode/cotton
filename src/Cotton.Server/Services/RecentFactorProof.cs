// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Microsoft.Extensions.Caching.Memory;

namespace Cotton.Server.Services
{
    public class RecentFactorProof(IMemoryCache cache)
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

        public void Record(Guid userId, string sessionId) =>
            cache.Set((typeof(RecentFactorProof), userId, sessionId), true, Lifetime);

        public bool Has(Guid userId, string? sessionId) =>
            sessionId is not null && cache.TryGetValue((typeof(RecentFactorProof), userId, sessionId), out _);
    }
}
