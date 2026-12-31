// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Models.Dto;
using Cotton.Server.Services.DatabaseIntegrity;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Sharing
{
    internal static class NodeUserShareQueryExtensions
    {
        public static async Task<IReadOnlyList<NodeUserShareDto>> ToValidDtosAsync(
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

            return shares.Select(NodeShareDtoMapper.ToDto).ToArray();
        }
    }
}
