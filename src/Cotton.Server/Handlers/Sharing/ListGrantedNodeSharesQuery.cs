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
    public record ListGrantedNodeSharesQuery(Guid OwnerUserId) : IRequest<IReadOnlyList<NodeUserShareDto>>;

    public class ListGrantedNodeSharesQueryHandler(
        CottonDbContext dbContext,
        IDatabaseIntegrityVerifier integrity)
        : IRequestHandler<ListGrantedNodeSharesQuery, IReadOnlyList<NodeUserShareDto>>
    {
        public async Task<IReadOnlyList<NodeUserShareDto>> Handle(
            ListGrantedNodeSharesQuery request,
            CancellationToken ct)
        {
            List<NodeUserShare> shares = await dbContext.NodeUserShares
                .Where(item => item.Node.OwnerId == request.OwnerUserId
                    && item.Node.Type == NodeType.Default
                    && item.Node.Layout.IsActive)
                .OrderBy(item => item.User.Username)
                .ThenBy(item => item.Id)
                .ToValidListAsync(dbContext, integrity, "node-user-shares.list-granted", ct);
            return [.. shares.Select(NodeShareDtoMapper.ToDto)];
        }
    }
}
