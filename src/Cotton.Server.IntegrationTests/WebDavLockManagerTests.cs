// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Services.WebDav;
using NUnit.Framework;

namespace Cotton.Server.IntegrationTests
{
    public class WebDavLockManagerTests
    {
        private static readonly HashSet<string> _noTokens = [];

        [Test]
        public void RequiresAncestorLockTokenUntilUnlocked()
        {
            WebDavLockManager locks = new();
            Guid userId = Guid.NewGuid();
            WebDavLockInfo lockInfo = locks.TryCreate(userId, "folder", TimeSpan.FromMinutes(1))!;

            Assert.Multiple(() =>
            {
                Assert.That(locks.IsSatisfied(userId, "folder/file.txt", _noTokens), Is.False);
                Assert.That(locks.IsSatisfied(userId, "folder/file.txt", new HashSet<string> { lockInfo.Token }), Is.True);
            });

            locks.Unlock(userId, "folder", lockInfo.Token);
            Assert.That(locks.IsSatisfied(userId, "folder/file.txt", _noTokens), Is.True);
        }

        [TestCase("Folder/Résumé.txt", "folder/resume.txt")]
        [TestCase("café.txt", "cafe\u0301.txt")]
        [TestCase("folder/file.txt", "folder//file.txt")]
        [TestCase("folder/file.txt", "folder\\file.txt")]
        [TestCase("folder/file.txt", " folder / file.txt. ")]
        public void EquivalentPaths_RequireSameLockToken(string path, string equivalentPath)
        {
            WebDavLockManager locks = new();
            Guid userId = Guid.NewGuid();
            WebDavLockInfo lockInfo = locks.TryCreate(userId, path, TimeSpan.FromMinutes(1))!;

            Assert.Multiple(() =>
            {
                Assert.That(locks.IsSatisfied(userId, equivalentPath, _noTokens), Is.False);
                Assert.That(locks.IsSatisfied(userId, equivalentPath, new HashSet<string> { lockInfo.Token }), Is.True);
            });

            locks.Unlock(userId, equivalentPath, lockInfo.Token);
            Assert.That(locks.IsSatisfied(userId, path, _noTokens), Is.True);
        }

        [Test]
        public void LiteralPercentName_HasSeparateLock()
        {
            WebDavLockManager locks = new();
            Guid userId = Guid.NewGuid();
            locks.TryCreate(userId, "invoiceA.txt", TimeSpan.FromMinutes(1));

            Assert.That(locks.IsSatisfied(userId, "invoice%41.txt", _noTokens), Is.True);
        }

        [Test]
        public void ExpiredLock_IsIgnored()
        {
            WebDavLockManager locks = new();
            Guid userId = Guid.NewGuid();
            locks.TryCreate(userId, "file.txt", TimeSpan.Zero);

            Assert.Multiple(() =>
            {
                Assert.That(locks.IsSatisfied(userId, "file.txt", _noTokens), Is.True);
                Assert.That(locks.TryCreate(userId, "file.txt", TimeSpan.FromMinutes(1)), Is.Not.Null);
            });
        }
    }
}
