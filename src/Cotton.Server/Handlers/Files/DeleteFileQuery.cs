// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Extensions;
using Cotton.Database.Models.Enums;
using Cotton.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Server.Services;
using Cotton.Server.Handlers.Nodes;
using Cotton.Topology.Abstractions;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cotton.Server.Handlers.Files
{
    public class DeleteFileQuery(Guid userId, Guid nodeFileId, bool skipTrash, string? expectedETag = null)
        : IRequest<Guid>
    {
        public Guid UserId { get; } = userId;

        public Guid NodeFileId { get; } = nodeFileId;

        public bool SkipTrash { get; } = skipTrash;

        public string? ExpectedETag { get; } = expectedETag;
    }

    public class DeleteFileQueryHandler(
        CottonDbContext _dbContext,
        ILayoutService _layouts,
        IMediator _mediator,
        ILogger<DeleteFileQueryHandler> _logger,
        UserStorageQuotaService _quota,
        ISyncChangeRecorder _syncChanges,
        ILayoutMutationGate _layoutGate,
        FileVersionService _versions)
            : IRequestHandler<DeleteFileQuery, Guid>
    {
        public async Task<Guid> Handle(DeleteFileQuery request, CancellationToken ct)
        {
            NodeFile original = await LoadFileAsync(_dbContext.NodeFiles.AsNoTracking(), request, ct);
            if (request.SkipTrash && FileVersionService.IsHistoricalVersion(original))
            {
                EnsureETagPrecondition(request, original);
                await _versions.DeleteHistoricalVersionAsync(request.UserId, original.Id, ct);
                return original.NodeId;
            }

            await using IAsyncDisposable layoutGate = await _layoutGate.EnterAsync(original.Node.LayoutId, ct);
            await using IDbContextTransaction? tx = _dbContext.Database.CurrentTransaction is null
                ? await _dbContext.Database.BeginTransactionAsync(ct)
                : null;

            NodeFile nodeFile = await LoadFileAsync(_dbContext.NodeFiles, request, ct);
            EnsureETagPrecondition(request, nodeFile);
            Guid parentNodeId = nodeFile.NodeId;
            long removedBytes = 0;
            if (request.SkipTrash)
            {
                removedBytes = await DeletePermanentlyAsync(request, nodeFile, ct);
            }
            else
            {
                await MoveToTrashAsync(request, nodeFile, ct);
            }

            if (tx is not null)
            {
                await tx.CommitAsync(ct);
            }

            _quota.RecordLogicalBytesRemoved(request.UserId, removedBytes);
            _logger.LogInformation("User {UserId} deleted file {NodeFileId}, skip trash: {SkipTrash}.",
                request.UserId, request.NodeFileId, request.SkipTrash);
            return parentNodeId;
        }

        private static async Task<NodeFile> LoadFileAsync(
            IQueryable<NodeFile> files,
            DeleteFileQuery request,
            CancellationToken ct)
        {
            return await files
                .Include(x => x.Node)
                .Include(x => x.FileManifest)
                .SingleOrDefaultAsync(x => x.Id == request.NodeFileId && x.OwnerId == request.UserId, ct)
                ?? throw new EntityNotFoundException(nameof(FileManifest), "File not found.");
        }

        private async Task<long> DeletePermanentlyAsync(DeleteFileQuery command, NodeFile nodeFile, CancellationToken ct)
        {
            long removedVersionBytes = await _versions.DeleteLineageVersionsAsync(command.UserId, nodeFile.Id, ct);
            await _dbContext.DownloadTokens.DeleteUserDownloadTokensForFileAsync(command.UserId, nodeFile.Id, ct);
            if (nodeFile.Node.Type == NodeType.Default)
            {
                _syncChanges.StageFileChange(SyncChangeKind.FileDeleted, nodeFile, nodeFile.Node.LayoutId);
            }
            _dbContext.NodeFiles.Remove(nodeFile);
            await _dbContext.SaveChangesAsync(ct);
            return nodeFile.FileManifest.SizeBytes + removedVersionBytes;
        }

        private async Task MoveToTrashAsync(DeleteFileQuery command, NodeFile nodeFile, CancellationToken ct)
        {
            if (nodeFile.Node.Type != NodeType.Default)
            {
                throw new EntityNotFoundException(nameof(FileManifest), "File is not in the active layout.");
            }

            IReadOnlyList<TrashParent> parents = await _mediator.Send(
                new CaptureTrashParentsQuery(command.UserId, nodeFile.NodeId), ct);
            nodeFile.Metadata = TrashParentMetadata.Write(nodeFile.Metadata, parents);

            Node trashItem = await _layouts.CreateTrashItemAsync(command.UserId, ct);
            _syncChanges.StageFileChange(SyncChangeKind.FileDeleted, nodeFile, nodeFile.Node.LayoutId);
            nodeFile.NodeId = trashItem.Id;
            DateTime now = DateTime.UtcNow;
            List<DownloadToken> activeShares = await _dbContext.DownloadTokens
                .Where(share => share.NodeFileId == nodeFile.Id && (!share.ExpiresAt.HasValue || share.ExpiresAt.Value > now))
                .ToListAsync(ct);
            foreach (DownloadToken share in activeShares)
            {
                share.ExpiresAt = now;
            }

            await _dbContext.SaveChangesAsync(ct);
        }

        private static void EnsureETagPrecondition(DeleteFileQuery request, NodeFile nodeFile)
        {
            if (!FileETags.MatchesIfMatchHeader(request.ExpectedETag, nodeFile))
            {
                throw new FilePreconditionFailedException<NodeFile>("File content changed before delete.");
            }
        }
    }
}
