// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Server.Models;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Sharing
{
    public record ResolveNodeAccessQuery(Guid ActorId, Guid NodeId) : IRequest<NodeAccess?>;

    public class ResolveNodeAccessQueryHandler(CottonDbContext dbContext)
        : IRequestHandler<ResolveNodeAccessQuery, NodeAccess?>
    {
        public Task<NodeAccess?> Handle(ResolveNodeAccessQuery request, CancellationToken ct)
        {
            return dbContext.Nodes
                .AsNoTracking()
                .Where(node => node.Id == request.NodeId && node.OwnerId == request.ActorId)
                .Select(node => new NodeAccess(request.ActorId, node.OwnerId))
                .SingleOrDefaultAsync(ct);
        }
    }
}
