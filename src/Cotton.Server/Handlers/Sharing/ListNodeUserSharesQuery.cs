// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Server.Models.Dto;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Sharing
{
    public record ListNodeUserSharesQuery(Guid OwnerUserId, Guid NodeId)
        : IRequest<IReadOnlyList<NodeUserShareDto>>;

    public class ListNodeUserSharesQueryHandler(
        CottonDbContext dbContext,
        IDatabaseIntegrityVerifier integrity)
        : IRequestHandler<ListNodeUserSharesQuery, IReadOnlyList<NodeUserShareDto>>
    {
        public async Task<IReadOnlyList<NodeUserShareDto>> Handle(
            ListNodeUserSharesQuery request,
            CancellationToken ct)
        {
            Node node = await dbContext.Nodes
                .Include(item => item.Owner)
                .SingleOrDefaultAsync(item => item.Id == request.NodeId
                    && item.OwnerId == request.OwnerUserId
                    && item.Type == NodeType.Default, ct)
                ?? throw new EntityNotFoundException<Node>("Folder not found.");
            integrity.RequireValid(dbContext, node, "node-user-shares.list-target");

            List<NodeUserShare> shares = await dbContext.NodeUserShares
                .Include(item => item.Node)
                    .ThenInclude(item => item.Owner)
                .Include(item => item.User)
                .Where(item => item.NodeId == node.Id)
                .OrderBy(item => item.User.Username)
                .ToListAsync(ct);
            foreach (NodeUserShare share in shares)
            {
                integrity.RequireValid(dbContext, share, "node-user-shares.list");
            }

            return shares.Select(NodeShareDtoMapper.ToDto).ToArray();
        }
    }
}
