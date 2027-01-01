// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Topology;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Sharing
{
    public record ResolveMountParentsQuery(IReadOnlyCollection<Guid> FolderIds)
        : IRequest<IReadOnlyDictionary<Guid, Guid[]>>;

    public class ResolveMountParentsQueryHandler(CottonDbContext dbContext)
        : IRequestHandler<ResolveMountParentsQuery, IReadOnlyDictionary<Guid, Guid[]>>
    {
        public async Task<IReadOnlyDictionary<Guid, Guid[]>> Handle(
            ResolveMountParentsQuery request,
            CancellationToken ct)
        {
            IQueryable<Guid> ownerIds = dbContext.Nodes
                .Where(node => request.FolderIds.Contains(node.Id))
                .Select(node => node.OwnerId);
            var mounts = await dbContext.NodeUserShares
                .Where(share => share.MountParentId != null && ownerIds.Contains(share.Node.OwnerId))
                .Select(share => new { share.NodeId, share.UserId, ParentId = share.MountParentId!.Value })
                .ToListAsync(ct);
            Dictionary<Guid, NodeLineageEntry> lineage = await NodeHierarchy.LoadLineageAsync(
                dbContext.Nodes, [.. mounts.Select(mount => mount.NodeId).Distinct()], ct);
            return mounts
                .Where(mount => IsInside(mount.NodeId, request.FolderIds, lineage))
                .GroupBy(mount => mount.UserId, mount => mount.ParentId)
                .ToDictionary(group => group.Key, group => group.Distinct().ToArray());
        }

        private static bool IsInside(
            Guid nodeId,
            IReadOnlyCollection<Guid> folderIds,
            Dictionary<Guid, NodeLineageEntry> lineage)
        {
            HashSet<Guid> visited = [];
            Guid? currentId = nodeId;
            while (currentId.HasValue && visited.Add(currentId.Value)
                && lineage.TryGetValue(currentId.Value, out NodeLineageEntry? node))
            {
                if (folderIds.Contains(node.Id))
                {
                    return true;
                }
                currentId = node.ParentId;
            }
            return false;
        }
    }
}
