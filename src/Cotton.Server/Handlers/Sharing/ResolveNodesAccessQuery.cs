// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models.Enums;
using Cotton.Database.Models;
using Cotton.Database;
using Cotton.Server.Models;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Topology;
using EasyExtensions.Mediator.Contracts;
using EasyExtensions.Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cotton.Server.Handlers.Sharing
{
    public record ResolveNodesAccessQuery(
        Guid ActorId,
        IReadOnlyCollection<Guid> NodeIds) : IRequest<IReadOnlyDictionary<Guid, NodeAccess>>;

    public class ResolveNodesAccessQueryHandler(
        CottonDbContext dbContext,
        IDatabaseIntegrityVerifier integrity)
        : IRequestHandler<ResolveNodesAccessQuery, IReadOnlyDictionary<Guid, NodeAccess>>
    {
        public async Task<IReadOnlyDictionary<Guid, NodeAccess>> Handle(ResolveNodesAccessQuery request, CancellationToken ct)
        {
            Dictionary<Guid, NodeAccess> accesses = await dbContext.Nodes
                .AsNoTracking()
                .Where(node => request.NodeIds.Contains(node.Id) && node.OwnerId == request.ActorId)
                .ToDictionaryAsync(
                    node => node.Id,
                    node => new NodeAccess(
                        request.ActorId,
                        node.OwnerId,
                        SharedRootId: null,
                        CanChangeContent: true,
                        CanChangeItem: true),
                    ct);
            if (accesses.Count == request.NodeIds.Count)
            {
                return accesses;
            }

            List<Guid> foreignIds = await dbContext.Nodes
                .AsNoTracking()
                .Where(node => request.NodeIds.Contains(node.Id)
                    && node.OwnerId != request.ActorId
                    && node.Type == NodeType.Default
                    && node.Layout.IsActive)
                .Select(node => node.Id)
                .ToListAsync(ct);
            if (foreignIds.Count > 0)
            {
                await AddSharedAsync(accesses, request.ActorId, foreignIds, ct);
            }

            return accesses;
        }

        private async Task AddSharedAsync(
            Dictionary<Guid, NodeAccess> accesses,
            Guid actorId,
            List<Guid> nodeIds,
            CancellationToken ct)
        {
            Dictionary<Guid, NodeLineageEntry> lineage = await NodeHierarchy.LoadLineageAsync(
                dbContext.Nodes.Where(node => node.Type == NodeType.Default), nodeIds, ct);
            DetachLoadedShares(actorId);
            Dictionary<Guid, NodeUserShare> shares = await dbContext.NodeUserShares
                .Where(share => share.UserId == actorId && lineage.Keys.Contains(share.NodeId))
                .ToDictionaryAsync(share => share.NodeId, ct);
            foreach (Guid nodeId in nodeIds)
            {
                List<NodeUserShare> granted = [.. ReadLineage(lineage, nodeId)
                    .Where(entry => shares.ContainsKey(entry.Id))
                    .Select(entry => shares[entry.Id])];
                if (granted.Count == 0)
                {
                    continue;
                }

                foreach (NodeUserShare share in granted)
                {
                    integrity.RequireValid(dbContext, share, "node.access");
                }

                List<NodeUserShare> editable = [.. granted
                    .Where(share => share.Permission == NodeUserSharePermission.Editor)];
                accesses[nodeId] = new NodeAccess(
                    actorId,
                    lineage[nodeId].OwnerId,
                    SharedRootId: granted[^1].NodeId,
                    CanChangeContent: editable.Count > 0,
                    CanChangeItem: editable.Any(share => share.NodeId != nodeId));
            }
        }

        private void DetachLoadedShares(Guid actorId)
        {
            List<EntityEntry<NodeUserShare>> loaded = [.. dbContext.ChangeTracker.Entries<NodeUserShare>()
                .Where(entry => entry.State == EntityState.Unchanged && entry.Entity.UserId == actorId)];
            foreach (EntityEntry<NodeUserShare> entry in loaded)
            {
                entry.State = EntityState.Detached;
            }
        }

        private static List<NodeLineageEntry> ReadLineage(
            Dictionary<Guid, NodeLineageEntry> lineage,
            Guid nodeId)
        {
            List<NodeLineageEntry> result = [];
            HashSet<Guid> visited = [];
            NodeLineageEntry? start = lineage.GetValueOrDefault(nodeId);
            NodeLineageEntry? current = start;
            while (current is not null && current.OwnerId == start!.OwnerId && current.LayoutId == start.LayoutId)
            {
                if (!visited.Add(current.Id))
                {
                    throw new NodeHierarchyException("Circular reference detected in node hierarchy.");
                }
                if (visited.Count > NodeHierarchy.DefaultMaxDepth)
                {
                    throw new NodeHierarchyException("Maximum node hierarchy depth exceeded.");
                }
                result.Add(current);
                current = current.ParentId.HasValue ? lineage.GetValueOrDefault(current.ParentId.Value) : null;
            }
            return result;
        }
    }
}
