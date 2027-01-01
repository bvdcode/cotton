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
    public record ListSharedNodesQuery(Guid UserId) : IRequest<IReadOnlyList<ReceivedNodeShareDto>>;

    public class ListSharedNodesQueryHandler(
        CottonDbContext dbContext,
        IDatabaseIntegrityVerifier integrity)
        : IRequestHandler<ListSharedNodesQuery, IReadOnlyList<ReceivedNodeShareDto>>
    {
        public async Task<IReadOnlyList<ReceivedNodeShareDto>> Handle(
            ListSharedNodesQuery request,
            CancellationToken ct)
        {
            List<NodeUserShare> shares = await dbContext.NodeUserShares
                .Include(item => item.MountParent)
                .Where(item => item.UserId == request.UserId
                    && item.Node.Type == NodeType.Default
                    && item.Node.Layout.IsActive)
                .OrderBy(item => item.Node.Name)
                .ThenBy(item => item.Id)
                .ToValidListAsync(dbContext, integrity, "node-user-shares.list-received", ct);
            return [.. shares.Select(NodeShareDtoMapper.ToReceivedDto)];
        }
    }
}
