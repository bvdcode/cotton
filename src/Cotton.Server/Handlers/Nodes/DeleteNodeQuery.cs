// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Extensions;
using Cotton.Database.Models.Enums;
using Cotton.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Server.Services;
using Cotton.Topology.Abstractions;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Models;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cotton.Server.Handlers.Nodes
{
    public class DeleteNodeQuery(Guid userId, Guid nodeId, bool skipTrash, bool onlyIfEmpty = false)
        : IRequest<DeletedItem>
    {
        public Guid UserId { get; } = userId;

        public Guid NodeId { get; } = nodeId;

        public bool SkipTrash { get; } = skipTrash;

        public bool OnlyIfEmpty { get; } = onlyIfEmpty;
    }

    public class DeleteNodeQueryHandler(
        CottonDbContext _dbContext,
        ILayoutService _layouts,
        IMediator _mediator,
        NodeSubtreeService _subtree,
        ILogger<DeleteNodeQueryHandler> _logger,
        UserStorageQuotaService _quota,
        ISyncChangeRecorder _syncChanges,
        ILayoutMutationGate _layoutGate,
        FileVersionService _versions)
            : IRequestHandler<DeleteNodeQuery, DeletedItem>
    {
        public async Task<DeletedItem> Handle(DeleteNodeQuery request, CancellationToken ct)
        {
            NodeAccess access = await _mediator.Send(
                new RequireNodeAccessQuery(request.UserId, request.NodeId, NodeAccessRight.Item), ct);
            Node node = await _dbContext.Nodes.AsNoTracking()
                .Where(x => x.Id == request.NodeId && x.OwnerId == access.OwnerId)
                .SingleOrDefaultAsync(cancellationToken: ct)
                    ?? throw new EntityNotFoundException(nameof(Node), "Folder not found.");
            if (node.ParentId is null)
            {
                throw new InvalidOperationException("Cannot delete root node.");
            }

            Guid parentNodeId = node.ParentId.Value;
            if (request.SkipTrash && !request.OnlyIfEmpty)
            {
                if (!access.IsOwner)
                {
                    throw new AccessDeniedException<Node>("Only the owner can permanently delete a folder.");
                }
                await DeletePermanentlyAsync(request, node, ct);
            }
            else
            {
                await RemoveFromLayoutAsync(request, node, ct);
            }

            return new DeletedItem(access.OwnerId, parentNodeId);
        }

        private async Task RemoveFromLayoutAsync(DeleteNodeQuery command, Node original, CancellationToken ct)
        {
            await using IAsyncDisposable layoutGate = await _layoutGate.EnterAsync(original.LayoutId, ct);
            await using IDbContextTransaction? tx = _dbContext.Database.CurrentTransaction is null
                ? await _dbContext.Database.BeginTransactionAsync(ct)
                : null;

            NodeAccess access = await _mediator.Send(
                new RequireNodeAccessQuery(command.UserId, command.NodeId, NodeAccessRight.Item), ct);
            Node node = await _dbContext.Nodes
                    .Where(x => x.Id == command.NodeId && x.OwnerId == access.OwnerId && x.LayoutId == original.LayoutId)
                    .SingleOrDefaultAsync(ct)
                ?? throw new EntityNotFoundException(nameof(Node), "Folder not found.");

            if (node.ParentId is null || node.Type != NodeType.Default)
            {
                throw new EntityNotFoundException(nameof(Node), "Folder is not in the active layout.");
            }

            if (node.ParentId != original.ParentId)
            {
                throw new DuplicateException("Folder has moved.");
            }
            if (command.OnlyIfEmpty &&
                (await _dbContext.Nodes.AnyAsync(x => x.ParentId == node.Id, ct) ||
                 await _dbContext.NodeFiles.AnyAsync(x => x.NodeId == node.Id, ct)))
            {
                throw new DuplicateException("Folder is no longer empty.");
            }

            _syncChanges.StageFolderChange(SyncChangeKind.FolderDeleted, node, node.ParentId.Value);
            if (command.SkipTrash && command.OnlyIfEmpty)
            {
                await _dbContext.NodeShareTokens.DeleteNodeShareTokensForNodesAsync([node.Id], ct);
                List<NodeUserShare> shares = await _dbContext.NodeUserShares
                    .Where(share => share.NodeId == node.Id)
                    .ToListAsync(ct);
                _dbContext.NodeUserShares.RemoveRange(shares);
                _dbContext.Nodes.Remove(node);
            }
            else
            {
                IReadOnlyList<TrashParent> parents = await _mediator.Send(
                    new CaptureTrashParentsQuery(access.OwnerId, node.ParentId.Value), ct);
                node.Metadata = TrashParentMetadata.Write(node.Metadata, parents);
                Node trashItem = await _layouts.CreateTrashItemAsync(access.OwnerId, ct);
                node.SetParent(trashItem, NodeType.Trash);
                await MoveDescendantsToTrashAsync(access.OwnerId, node.Id, ct);
            }

            await _dbContext.SaveChangesAsync(ct);
            if (tx is not null)
            {
                await tx.CommitAsync(ct);
            }

            _logger.LogInformation("User {UserId} deleted node {NodeId}, skip trash: {SkipTrash}.",
                command.UserId, command.NodeId, command.SkipTrash);
        }

        private async Task MoveDescendantsToTrashAsync(Guid userId, Guid rootId, CancellationToken ct)
        {
            Guid[] ids = (await _subtree.CollectSubtreeIdsAsync(userId, rootId, ct)).ToArray();

            List<Node> nodes = await _dbContext.Nodes
                .Where(x => x.OwnerId == userId && ids.Contains(x.Id))
                .ToListAsync(ct);
            foreach (Node descendant in nodes)
            {
                descendant.Type = NodeType.Trash;
            }

            DateTime now = DateTime.UtcNow;
            List<DownloadToken> downloadTokens = await _dbContext.DownloadTokens
                .Where(t => t.CreatedByUserId == userId && ids.Contains(t.NodeFile.NodeId)
                    && (!t.ExpiresAt.HasValue || t.ExpiresAt.Value > now))
                .ToListAsync(ct);
            foreach (DownloadToken token in downloadTokens)
            {
                token.ExpiresAt = now;
            }
        }

        private async Task DeletePermanentlyAsync(DeleteNodeQuery command, Node original, CancellationToken ct)
        {
            await using IAsyncDisposable layoutGate = await _layoutGate.EnterAsync(original.LayoutId, ct);
            await using IDbContextTransaction tx = await _dbContext.Database.BeginTransactionAsync(ct);

            Node node = await _dbContext.Nodes.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == command.NodeId && x.OwnerId == command.UserId, ct)
                ?? throw new EntityNotFoundException(nameof(Node), "Folder not found.");
            HashSet<Guid> nodeIds = await _subtree.CollectSubtreeIdsAsync(command.UserId, node.Id, ct);

            if (await _versions.ContainsHistoricalVersionsAsync(command.UserId, nodeIds, ct))
            {
                throw new BadRequestException<Node>("File version containers cannot be deleted directly.");
            }

            await _dbContext.NodeShareTokens.DeleteNodeShareTokensForNodesAsync(nodeIds, ct);

            List<NodeUserShare> shares = await _dbContext.NodeUserShares
                .Where(share => nodeIds.Contains(share.NodeId))
                .ToListAsync(ct);
            _dbContext.NodeUserShares.RemoveRange(shares);

            await _dbContext.DownloadTokens.DeleteUserDownloadTokensForNodesAsync(command.UserId, nodeIds, ct);

            List<NodeFile> nodeFiles = await _dbContext.NodeFiles
                .Include(x => x.FileManifest)
                .Where(x => x.OwnerId == command.UserId && nodeIds.Contains(x.NodeId))
                .ToListAsync(ct);
            Guid[] nodeFileIds = [.. nodeFiles.Select(x => x.Id)];
            long removedVersionBytes = await _versions.DeleteLineageVersionsForCurrentFilesAsync(
                command.UserId,
                nodeFileIds,
                ct);
            long removedBytes = nodeFiles.Sum(x => x.FileManifest.SizeBytes) + removedVersionBytes;
            _dbContext.NodeFiles.RemoveRange(nodeFiles);

            List<Node> nodesToDelete = await _dbContext.Nodes
                .Where(x => x.OwnerId == command.UserId && nodeIds.Contains(x.Id))
                .ToListAsync(ct);

            // Delete deepest nodes first to satisfy self-referencing FK restrictions.
            // A simple leaves-first order: nodes with non-null ParentId first.
            nodesToDelete.Sort((a, b) => (a.ParentId is null).CompareTo(b.ParentId is null));

            if (node.Type == NodeType.Default && node.ParentId.HasValue)
            {
                _syncChanges.StageFolderChange(SyncChangeKind.FolderDeleted, node, node.ParentId.Value);
            }
            _dbContext.Nodes.RemoveRange(nodesToDelete);
            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            _quota.RecordLogicalBytesRemoved(command.UserId, removedBytes);

            _logger.LogInformation("User {UserId} permanently deleted node {NodeId} recursively ({Count} nodes, {Files} files).",
                command.UserId, command.NodeId, nodesToDelete.Count, nodeFiles.Count);
        }
    }
}
