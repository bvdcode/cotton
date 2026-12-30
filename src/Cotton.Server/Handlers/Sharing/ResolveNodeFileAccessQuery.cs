// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Server.Models;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Sharing
{
    public record ResolveNodeFileAccessQuery(Guid ActorId, Guid NodeFileId) : IRequest<NodeAccess?>;

    public class ResolveNodeFileAccessQueryHandler(
        CottonDbContext dbContext,
        IMediator mediator)
        : IRequestHandler<ResolveNodeFileAccessQuery, NodeAccess?>
    {
        public async Task<NodeAccess?> Handle(ResolveNodeFileAccessQuery request, CancellationToken ct)
        {
            var file = await dbContext.NodeFiles
                .AsNoTracking()
                .Where(nodeFile => nodeFile.Id == request.NodeFileId)
                .Select(nodeFile => new { nodeFile.NodeId, nodeFile.OwnerId })
                .SingleOrDefaultAsync(ct);
            if (file is null)
            {
                return null;
            }

            NodeAccess? access = await mediator.Send(
                new ResolveNodeAccessQuery(request.ActorId, file.NodeId),
                ct);
            if (access is null || access.OwnerId != file.OwnerId)
            {
                return null;
            }

            return access;
        }
    }
}
