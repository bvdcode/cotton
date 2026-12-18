// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Microsoft.Extensions.Caching.Memory;

namespace Cotton.Server.IntegrationTests
{
    public class RecentFactorProofTests
    {
        [Test]
        public void Invalidation_RejectsPendingProofAndPreservesLaterSignIn()
        {
            using MemoryCache cache = new(new MemoryCacheOptions());
            RecentFactorProof proof = new(cache);
            Guid userId = Guid.NewGuid();
            Action pending = proof.Prepare(userId, "pending");
            Assert.That(proof.Has(userId, "pending"), Is.False);

            proof.Invalidate(userId);
            Action fresh = proof.Prepare(userId, "fresh");
            fresh();
            pending();

            Assert.That(proof.Has(userId, "pending"), Is.False);
            Assert.That(proof.Has(userId, "fresh"), Is.True);
        }
    }
}
