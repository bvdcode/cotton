// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Server.Models.Dto;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Sharing
{
    public record ListSharedNodesQuery(Guid UserId) : IRequest<IReadOnlyList<NodeUserShareDto>>;

    public class ListSharedNodesQueryHandler(
        CottonDbContext dbContext,
        IDatabaseIntegrityVerifier integrity)
        : IRequestHandler<ListSharedNodesQuery, IReadOnlyList<NodeUserShareDto>>
    {
        public async Task<IReadOnlyList<NodeUserShareDto>> Handle(
            ListSharedNodesQuery request,
            CancellationToken ct)
        {
            List<NodeUserShare> shares = await dbContext.NodeUserShares
                .Include(item => item.Node)
                    .ThenInclude(item => item.Owner)
                .Include(item => item.User)
                .Where(item => item.UserId == request.UserId
                    && item.Node.Type == NodeType.Default
                    && item.Node.Layout.IsActive)
                .OrderBy(item => item.Node.Name)
                .ThenBy(item => item.Id)
                .ToListAsync(ct);
            foreach (NodeUserShare share in shares)
            {
                integrity.RequireValid(dbContext, share, "node-user-shares.list-received");
            }

            return shares.Select(NodeShareDtoMapper.ToDto).ToArray();
        }
    }
}
