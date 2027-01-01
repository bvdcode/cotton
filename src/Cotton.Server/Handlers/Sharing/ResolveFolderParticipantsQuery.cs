// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Server.Models;
using Cotton.Topology;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Sharing
{
    public record ResolveFolderParticipantsQuery(Guid OwnerId, IReadOnlyCollection<Guid> FolderIds)
        : IRequest<IReadOnlyDictionary<Guid, IReadOnlyCollection<Guid>>>;

    public class ResolveFolderParticipantsQueryHandler(CottonDbContext dbContext, IMediator mediator)
        : IRequestHandler<ResolveFolderParticipantsQuery, IReadOnlyDictionary<Guid, IReadOnlyCollection<Guid>>>
    {
        public async Task<IReadOnlyDictionary<Guid, IReadOnlyCollection<Guid>>> Handle(
            ResolveFolderParticipantsQuery request,
            CancellationToken ct)
        {
            Dictionary<Guid, IReadOnlyCollection<Guid>> participants = [];
            if (!await dbContext.NodeUserShares.AnyAsync(share => share.Node.OwnerId == request.OwnerId, ct))
            {
                return participants;
            }

            Dictionary<Guid, NodeLineageEntry> lineage = await NodeHierarchy.LoadLineageAsync(
                dbContext.Nodes.Where(node => node.OwnerId == request.OwnerId), request.FolderIds, ct);
            List<Guid> userIds = await dbContext.NodeUserShares
                .Where(share => lineage.Keys.Contains(share.NodeId))
                .Select(share => share.UserId)
                .Distinct()
                .ToListAsync(ct);
            foreach (Guid userId in userIds)
            {
                IReadOnlyDictionary<Guid, NodeAccess> accesses = await mediator.Send(
                    new ResolveNodesAccessQuery(userId, request.FolderIds), ct);
                if (accesses.Count > 0)
                {
                    participants[userId] = [.. accesses.Keys];
                }
            }

            return participants;
        }
    }
}
