// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Files;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Server.Jobs;
using Cotton.Server.Models;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Notifications;
using Cotton.Server.Services;
using Cotton.Server.Extensions;
using Cotton.Validators;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using EasyExtensions.Quartz.Extensions;
using Mapster;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Quartz;

namespace Cotton.Server.Handlers.Files
{
    public record UpdateFileContentRequest(
        Guid UserId,
        Guid NodeFileId,
        string Name,
        string ContentType,
        string Hash,
        string[] ChunkHashes,
        Dictionary<string, string>? Metadata,
        string? ExpectedETag) : IRequest<UpdateFileContentResult>;

    public class UpdateFileContentRequestHandler(
        CottonDbContext _dbContext,
        ISyncChangeRecorder _syncChanges,
        FileManifestService _fileManifestService,
        FileVersionService _versions,
        UserStorageQuotaService _quota,
        ILayoutMutationGate _layoutGate,
        ISchedulerFactory _scheduler,
        IEventNotificationService _notifications,
        CommittedMutationEffects _effects,
        IMediator _mediator)
        : IRequestHandler<UpdateFileContentRequest, UpdateFileContentResult>
    {
        public async Task<UpdateFileContentResult> Handle(
            UpdateFileContentRequest request,
            CancellationToken ct)
        {
            bool isValidName = NameValidator.TryNormalizeAndValidate(
                request.Name,
                out string normalizedName,
                out string? errorMessage);
            if (!isValidName)
            {
                return Failure(UpdateFileContentStatus.InvalidName, errorMessage);
            }

            NodeAccess fileAccess = await _mediator.Send(
                new RequireNodeFileAccessQuery(request.UserId, request.NodeFileId), ct);

            Guid layoutId = await GetOwnedFileLayoutIdAsync(fileAccess.OwnerId, request.NodeFileId, ct)
                ?? throw new EntityNotFoundException<NodeFile>("Node file not found.");

            byte[] proposedHash = Hasher.FromHexStringHash(request.Hash);
            FileManifest newFile = await ResolveUpdateManifestAsync(
                request,
                proposedHash,
                ct);

            NodeFile nodeFile;
            long addedBytes;
            FileVersionCaptureResult capture;
            await using (IAsyncDisposable layoutGate = await _layoutGate.EnterAsync(
                layoutId,
                ct))
            await using (IAsyncDisposable quotaGate = await _quota.EnterMutationAsync(
                fileAccess.OwnerId,
                ct))
            await using (IDbContextTransaction tx = await _dbContext.Database
                .BeginTransactionAsync(ct))
            {
                fileAccess = await _mediator.Send(
                    new RequireNodeFileAccessQuery(request.UserId, request.NodeFileId), ct);
                NodeFile? loadedNodeFile = await LoadEditableNodeFileAsync(
                    request,
                    fileAccess.OwnerId,
                    ct);
                if (loadedNodeFile is null)
                {
                    return Failure(
                        UpdateFileContentStatus.FileNotFound,
                        "Node file not found.");
                }

                nodeFile = loadedNodeFile;

                if (!FileETags.MatchesIfMatchHeader(request.ExpectedETag, nodeFile))
                {
                    throw new FilePreconditionFailedException<NodeFile>(
                        "File content changed before update.");
                }

                string nameKey = NameValidator.NormalizeAndGetNameKey(normalizedName);
                string? conflictMessage = await FindNameConflictAsync(
                    nodeFile,
                    request,
                    fileAccess.OwnerId,
                    nameKey,
                    ct);
                if (conflictMessage is not null)
                {
                    return Failure(
                        UpdateFileContentStatus.NameConflict,
                        conflictMessage);
                }

                addedBytes = await _quota.EnsureCanChangeFileManifestAsync(
                    fileAccess.OwnerId,
                    nodeFile.Id,
                    newFile.Id,
                    ct);
                capture = await ApplyUpdatedContentAsync(
                    nodeFile,
                    newFile,
                    proposedHash,
                    normalizedName,
                    request.Metadata,
                    fileAccess.OwnerId,
                    ct);

                _syncChanges.StageFileChange(
                    SyncChangeKind.FileContentUpdated,
                    nodeFile,
                    layoutId);
                await _dbContext.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }

            _quota.RecordLogicalBytesAdded(fileAccess.OwnerId, addedBytes);
            if (capture.RemovedBytes > 0)
            {
                _quota.RecordLogicalBytesRemoved(
                    fileAccess.OwnerId,
                    capture.RemovedBytes);
            }

            NodeFileManifestDto file = nodeFile.Adapt<NodeFileManifestDto>();
            await _effects.RunAsync(nameof(ComputeManifestHashesJob), () => _scheduler.TriggerJobAsync<ComputeManifestHashesJob>());
            await _effects.RunAsync(nameof(GeneratePreviewJob), () => _scheduler.TriggerJobAsync<GeneratePreviewJob>());
            await _effects.RunAsync(nameof(GenerateFileEmbeddingsJob), () => _scheduler.TriggerJobAsync<GenerateFileEmbeddingsJob>());
            await _effects.RunAsync(nameof(ExtractFileMetadataJob), () => _scheduler.TriggerJobAsync<ExtractFileMetadataJob>());
            await _effects.RunAsync(nameof(IEventNotificationService.NotifyFileUpdatedAsync),
                () => _notifications.NotifyFileUpdatedAsync(file, CancellationToken.None));

            await _effects.RunAsync(nameof(FileUploadedNotification), () => _mediator.Publish(
                new FileUploadedNotification(fileAccess.OwnerId, file.NodeId, file.Id), CancellationToken.None));
            return new UpdateFileContentResult(
                UpdateFileContentStatus.Updated,
                file);
        }

        private async Task<Guid?> GetOwnedFileLayoutIdAsync(
            Guid ownerId,
            Guid nodeFileId,
            CancellationToken ct)
        {
            return await _dbContext.NodeFiles
                .AsNoTracking()
                .Where(x => x.Id == nodeFileId
                    && x.OwnerId == ownerId)
                .Select(x => (Guid?)x.Node.LayoutId)
                .SingleOrDefaultAsync(ct);
        }

        private async Task<FileManifest> ResolveUpdateManifestAsync(
            UpdateFileContentRequest request,
            byte[] proposedHash,
            CancellationToken ct)
        {
            List<Chunk> chunks = await _fileManifestService.GetChunksAsync(
                request.ChunkHashes,
                request.UserId,
                ct);
            return await _fileManifestService.GetReusableOwnedManifestAsync(
                proposedHash,
                request.UserId,
                cancellationToken: ct)
                ?? await _fileManifestService.CreateNewFileManifestAsync(
                    chunks,
                    proposedHash,
                    request.UserId,
                    cancellationToken: ct);
        }

        private async Task<NodeFile?> LoadEditableNodeFileAsync(
            UpdateFileContentRequest request,
            Guid ownerId,
            CancellationToken ct)
        {
            return await _dbContext.NodeFiles
                .Include(x => x.Node)
                .Include(x => x.FileManifest)
                .Where(x => x.Id == request.NodeFileId
                    && x.OwnerId == ownerId
                    && x.Node.Type == NodeType.Default)
                .SingleOrDefaultAsync(ct);
        }

        private async Task<string?> FindNameConflictAsync(
            NodeFile nodeFile,
            UpdateFileContentRequest request,
            Guid ownerId,
            string nameKey,
            CancellationToken ct)
        {
            if (string.Equals(nodeFile.NameKey, nameKey, StringComparison.Ordinal))
            {
                return null;
            }

            bool fileExists = await _dbContext.NodeFiles.AnyAsync(
                x => x.NodeId == nodeFile.NodeId
                    && x.OwnerId == ownerId
                    && x.NameKey == nameKey
                    && x.Id != request.NodeFileId,
                ct);
            if (fileExists)
            {
                return "A file with the same name key already exists in this folder: " + nameKey;
            }

            bool nodeExists = await _dbContext.Nodes.AnyAsync(
                x => x.ParentId == nodeFile.NodeId
                    && x.OwnerId == ownerId
                    && x.Type == nodeFile.Node.Type
                    && x.NameKey == nameKey,
                ct);
            return nodeExists
                ? "A folder with the same name key already exists in this folder: " + nameKey
                : null;
        }

        private async Task<FileVersionCaptureResult> ApplyUpdatedContentAsync(
            NodeFile nodeFile,
            FileManifest newFile,
            byte[] proposedHash,
            string normalizedName,
            Dictionary<string, string>? metadata,
            Guid userId,
            CancellationToken ct)
        {
            FileVersionCaptureResult capture = FileVersionCaptureResult.Empty;
            if (!nodeFile.FileManifest.ProposedContentHash.SequenceEqual(proposedHash))
            {
                capture = await _versions.CaptureAndUpdateManifestAsync(
                    nodeFile,
                    newFile.Id,
                    userId,
                    ct);
                nodeFile.FileManifest = newFile;
            }

            nodeFile.SetName(normalizedName);
            nodeFile.FileManifest.ResetFailedPreview();
            if (metadata is not null)
            {
                nodeFile.Metadata = metadata.Count > 0
                    ? new Dictionary<string, string>(metadata)
                    : [];
            }

            return capture;
        }

        private static UpdateFileContentResult Failure(
            UpdateFileContentStatus status,
            string? error) => new(status, Error: error);
    }
}
