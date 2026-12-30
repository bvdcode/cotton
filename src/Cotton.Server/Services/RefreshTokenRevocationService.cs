// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using EasyExtensions.EntityFrameworkCore.Database;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Services
{
    public class RefreshTokenRevocationService(CottonDbContext _dbContext)
    {
        private const int BatchSize = 1_000;

        public Task<RefreshTokenRevocationResult> RevokeSessionAsync(
            Guid userId,
            string sessionId,
            DateTime revokedAt,
            CancellationToken cancellationToken)
        {
            return RevokeAsync(
                _dbContext.RefreshTokens
                    .Where(x => x.UserId == userId && x.SessionId == sessionId && x.RevokedAt == null),
                revokedAt,
                cancellationToken);
        }

        public Task<RefreshTokenRevocationResult> RevokeUserSessionsAsync(
            Guid userId,
            DateTime revokedAt,
            CancellationToken cancellationToken)
        {
            return RevokeAsync(
                _dbContext.RefreshTokens
                    .Where(x => x.UserId == userId && x.RevokedAt == null),
                revokedAt,
                cancellationToken);
        }

        public Task<RefreshTokenRevocationResult> RevokeOlderSessionTokensAsync(
            Guid userId,
            string sessionId,
            DateTime createdBefore,
            DateTime revokedAt,
            CancellationToken cancellationToken)
        {
            return RevokeAsync(
                _dbContext.RefreshTokens
                    .Where(x => x.UserId == userId
                        && x.SessionId == sessionId
                        && x.RevokedAt == null
                        && x.CreatedAt < createdBefore),
                revokedAt,
                cancellationToken);
        }

        private async Task<RefreshTokenRevocationResult> RevokeAsync(
            IQueryable<ExtendedRefreshToken> query,
            DateTime revokedAt,
            CancellationToken cancellationToken)
        {
            int revoked = 0;
            List<string> sessionIds = new List<string>();
            HashSet<string> seenSessionIds = new HashSet<string>(StringComparer.Ordinal);
            while (true)
            {
                List<ExtendedRefreshToken> tokens = await query
                    .OrderBy(x => x.Id)
                    .Take(BatchSize)
                    .ToListAsync(cancellationToken);
                if (tokens.Count == 0)
                {
                    return new RefreshTokenRevocationResult(revoked, sessionIds);
                }

                foreach (ExtendedRefreshToken token in tokens)
                {
                    if (!string.IsNullOrWhiteSpace(token.SessionId) && seenSessionIds.Add(token.SessionId))
                    {
                        sessionIds.Add(token.SessionId);
                    }

                    token.RevokedAt = revokedAt;
                }

                revoked += tokens.Count;
                await _dbContext.SaveChangesAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
            }
        }
    }
}
