// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Topology;
using Cotton.Database.Models;
using Cotton.Nodes;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Models;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Mapster;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Nodes
{
    public record GetOwnedNodeQuery(
        Guid UserId,
        Guid NodeId) : IRequest<NodeDto?>;

    public class GetOwnedNodeQueryHandler(
        CottonDbContext _dbContext,
        IMediator _mediator)
        : IRequestHandler<GetOwnedNodeQuery, NodeDto?>
    {
        public async Task<NodeDto?> Handle(
            GetOwnedNodeQuery request,
            CancellationToken ct)
        {
            NodeAccess? access = await _mediator.Send(
                new ResolveNodeAccessQuery(request.UserId, request.NodeId),
                ct);
            if (access is null)
            {
                return null;
            }

            Node? node = await _dbContext.Nodes.AccessibleTo(access.OwnerId)
                .AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == request.NodeId, ct);
            if (node is null)
            {
                return null;
            }

            return NodeAccessDtoMapper.ToDto(node, access);
        }
    }
}
