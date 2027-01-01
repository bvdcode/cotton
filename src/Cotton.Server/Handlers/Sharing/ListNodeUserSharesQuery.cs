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
                .Where(item => item.NodeId == node.Id)
                .OrderBy(item => item.User.Username)
                .ToValidListAsync(dbContext, integrity, "node-user-shares.list", ct);
            return [.. shares.Select(NodeShareDtoMapper.ToDto)];
        }
    }
}
