// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Server.Services;
using Cotton.Topology;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Nodes
{
    public record DuplicateFolderRequest(
        Node Source,
        Node Parent,
        string Name,
        Dictionary<string, string?>? Metadata = null) : IRequest<DuplicatedFolder>;

    public class DuplicateFolderRequestHandler(
        CottonDbContext _dbContext,
        UserStorageQuotaService _quota,
        ISyncChangeRecorder _syncChanges,
        ILogger<DuplicateFolderRequestHandler> _logger) : IRequestHandler<DuplicateFolderRequest, DuplicatedFolder>
    {
        private const int BatchSize = 256;

        public async Task<DuplicatedFolder> Handle(DuplicateFolderRequest request, CancellationToken ct)
        {
            Node source = request.Source;
            await ValidateTargetAsync(source, request.Parent.Id, ct);
            Node copy = source.CopyTo(request.Parent, request.Name);
            copy.Metadata = NodeMetadataPatch.Apply(copy.Metadata, request.Metadata);
            _dbContext.Nodes.Add(copy);
            _syncChanges.StageFolderChange(SyncChangeKind.FolderCreated, copy, request.Parent.Id);
            await SaveBatchAsync(ct);
            long addedBytes = await CopyContentsAsync(source, copy, 0, ct);
            return new DuplicatedFolder(copy, addedBytes);
        }

        private async Task ValidateTargetAsync(Node source, Guid parentId, CancellationToken ct)
        {
            try
            {
                await foreach (Node ancestor in NodeHierarchy.ReadAncestorsAsync(
                    _dbContext.Nodes.AsNoTracking().Where(x => x.OwnerId == source.OwnerId && x.LayoutId == source.LayoutId),
                    parentId, maxDepth: int.MaxValue, cancellationToken: ct))
                {
                    if (ancestor.Id == source.Id)
                    {
                        throw new InvalidFolderCopyException("Cannot copy a folder into itself or its descendant.");
                    }
                }
            }
            catch (NodeHierarchyException exception)
            {
                _logger.LogWarning(exception, "Cannot copy within an invalid folder hierarchy");
                throw new InvalidFolderCopyException("Folder hierarchy contains a cycle.");
            }
        }

        private async Task<long> CopyContentsAsync(Node source, Node target, long addedBytes, CancellationToken ct)
        {
            Guid? afterFileId = null;
            while (true)
            {
                List<NodeFile> files = await _dbContext.NodeFiles.AsNoTracking().Include(x => x.FileManifest)
                    .Where(x => x.NodeId == source.Id && x.OwnerId == source.OwnerId
                        && (!afterFileId.HasValue || x.Id.CompareTo(afterFileId.Value) > 0))
                    .OrderBy(x => x.Id).Take(BatchSize).ToListAsync(ct);
                if (files.Count == 0)
                {
                    break;
                }
                long batchBytes = files.Sum(x => x.FileManifest.SizeBytes);
                await _quota.ReserveFileReferencesAsync(source.OwnerId, batchBytes, ct);
                addedBytes = checked(addedBytes + batchBytes);
                foreach (NodeFile file in files)
                {
                    NodeFile copy = file.CopyTo(target, file.Name);
                    _dbContext.NodeFiles.Add(copy);
                    _syncChanges.StageFileChange(SyncChangeKind.FileCreated, copy, target.LayoutId);
                }
                await SaveBatchAsync(ct);
                afterFileId = files[^1].Id;
            }

            Guid? afterNodeId = null;
            while (true)
            {
                List<Node> children = await _dbContext.Nodes.AsNoTracking()
                    .Where(x => x.ParentId == source.Id && x.OwnerId == source.OwnerId
                        && x.LayoutId == source.LayoutId && x.Type == NodeType.Default
                        && (!afterNodeId.HasValue || x.Id.CompareTo(afterNodeId.Value) > 0))
                    .OrderBy(x => x.Id).Take(BatchSize).ToListAsync(ct);
                if (children.Count == 0)
                {
                    break;
                }
                foreach (Node child in children)
                {
                    Node copy = child.CopyTo(target, child.Name);
                    _dbContext.Nodes.Add(copy);
                    _syncChanges.StageFolderChange(SyncChangeKind.FolderCreated, copy, target.Id);
                    await SaveBatchAsync(ct);
                    addedBytes = await CopyContentsAsync(child, copy, addedBytes, ct);
                }
                afterNodeId = children[^1].Id;
            }
            return addedBytes;
        }

        private async Task SaveBatchAsync(CancellationToken ct)
        {
            await _dbContext.SaveChangesAsync(ct);
            _dbContext.ChangeTracker.Clear();
        }
    }
}
