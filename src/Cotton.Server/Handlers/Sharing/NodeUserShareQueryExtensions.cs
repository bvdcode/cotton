// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Services.DatabaseIntegrity;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Sharing
{
    internal static class NodeUserShareQueryExtensions
    {
        public static async Task RemoveSharesForNodesAsync(
            this CottonDbContext dbContext,
            IReadOnlyCollection<Guid> nodeIds,
            CancellationToken ct)
        {
            List<NodeUserShare> shares = await dbContext.NodeUserShares
                .Where(share => nodeIds.Contains(share.NodeId))
                .ToListAsync(ct);
            dbContext.NodeUserShares.RemoveRange(shares);
            List<NodeUserShare> mounted = await dbContext.NodeUserShares
                .Where(share => share.MountParentId.HasValue && nodeIds.Contains(share.MountParentId.Value))
                .ToListAsync(ct);
            foreach (NodeUserShare share in mounted)
            {
                share.MountParentId = null;
                share.MountName = null;
            }
        }

        public static async Task<List<NodeUserShare>> ToValidListAsync(
            this IQueryable<NodeUserShare> query,
            CottonDbContext dbContext,
            IDatabaseIntegrityVerifier integrity,
            string boundary,
            CancellationToken ct)
        {
            List<NodeUserShare> shares = await query
                .Include(item => item.Node)
                    .ThenInclude(item => item.Owner)
                .Include(item => item.User)
                .ToListAsync(ct);
            foreach (NodeUserShare share in shares)
            {
                integrity.RequireValid(dbContext, share, boundary);
            }

            return shares;
        }
    }
}
