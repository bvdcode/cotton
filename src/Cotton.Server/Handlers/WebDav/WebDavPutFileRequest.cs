// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Server.Extensions;
using Cotton.Server.Jobs;
using Cotton.Server.Notifications;
using Cotton.Server.Models;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Server.Services.WebDav;
using Cotton.Validators;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using EasyExtensions.Quartz.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Quartz;

namespace Cotton.Server.Handlers.WebDav
{
    public record WebDavPutFileRequest(
        Guid UserId,
        string Path,
        Stream Content,
        string? ContentType,
        bool Overwrite = true,
        long? ContentLength = null,
        WebDavPreconditions? Preconditions = null) : IRequest<WebDavPutFileResult>;

    public class WebDavPutFileRequestHandler(
        CottonDbContext _dbContext,
        ISchedulerFactory _scheduler,
        FileVersionService _versions,
        WebDavPutContentReader _contentReader,
        IWebDavPathResolver _pathResolver,
        FileManifestService _fileManifestService,
        IDatabaseIntegrityVerifier _integrity,
        UserStorageQuotaService _quota,
        IEventNotificationService _eventNotification,
        CommittedMutationEffects _effects,
        ISyncChangeRecorder _syncChanges,
        ILayoutMutationGate _layoutGate,
        ILogger<WebDavPutFileRequestHandler> _logger,
        IMediator _mediator)
        : IRequestHandler<WebDavPutFileRequest, WebDavPutFileResult>
    {
        private record PutTarget(
            WebDavResolveResult Existing,
            WebDavParentResult Parent,
            string ResourceName,
            string NameKey,
            bool Created);

        private static WebDavPutFileResult Fail(WebDavPutFileError error) => new(false, false, error);

        public async Task<WebDavPutFileResult> Handle(WebDavPutFileRequest request, CancellationToken ct)
        {
            var (target, targetError) = await TryResolveAndValidateTargetAsync(request, ct);
            if (targetError is not null)
            {
                return targetError;
            }

            WebDavPutFileResult? quotaPreflightError = await TryPreflightKnownLengthQuotaAsync(request, target!, ct);
            if (quotaPreflightError is not null)
            {
                return quotaPreflightError;
            }

            var (content, contentError) = await _contentReader.ReadAsync(request, ct);
            if (contentError is not null)
            {
                return contentError;
            }

            FileManifest fileManifest = await GetOrCreateFileManifestAsync(
                chunks: content!.Chunks,
                fileHash: content.FileHash,
                userId: request.UserId,
                ct);

            // Re-resolve the target inside the transaction: the original path result can be stale after a long upload stream.
            Guid expectedLayoutId = target!.Parent.ParentNode!.LayoutId;
            await using IAsyncDisposable layoutGate = await _layoutGate.EnterAsync(expectedLayoutId, ct);
            (PutTarget? finalTarget, NodeFile? resultNodeFile, WebDavPutFileResult? commitError) =
                await CommitPutAsync(request, fileManifest.Id, expectedLayoutId, ct);
            if (commitError is not null)
            {
                return commitError;
            }

            await NotifyPutCompletedAsync(
                request,
                created: finalTarget!.Created,
                chunkCount: content.Chunks.Count,
                nodeFileId: resultNodeFile!.Id,
                ct);
            await _effects.RunAsync(nameof(FileUploadedNotification), () => _mediator.Publish(
                new FileUploadedNotification(request.UserId, resultNodeFile.NodeId, resultNodeFile.Id), CancellationToken.None));
            return new WebDavPutFileResult(true, finalTarget.Created, null, resultNodeFile.Id);
        }

        private async Task<(PutTarget? Target, NodeFile? NodeFile, WebDavPutFileResult? Error)> CommitPutAsync(
            WebDavPutFileRequest request,
            Guid fileManifestId,
            Guid expectedLayoutId,
            CancellationToken ct)
        {
            await using (IAsyncDisposable quotaGate = await _quota.EnterMutationAsync(request.UserId, ct))
            await using (IDbContextTransaction tx = await _dbContext.Database.BeginTransactionAsync(ct))
            {
                (PutTarget? refreshedTarget, WebDavPutFileResult? refreshedTargetError) = await TryResolveAndValidateTargetAsync(request, ct);
                if (refreshedTargetError is not null)
                {
                    return (null, null, refreshedTargetError);
                }

                PutTarget finalTarget = refreshedTarget!;
                if (finalTarget.Parent.ParentNode!.LayoutId != expectedLayoutId)
                {
                    _logger.LogDebug("WebDAV PUT: Parent layout changed before commit: {Path}", request.Path);
                    return (null, null, Fail(WebDavPutFileError.ParentNotFound));
                }

                (WebDavPutFileResult? quotaError, long addedBytes) = await TryEnsureQuotaAsync(request, finalTarget, fileManifestId, ct);
                if (quotaError is not null)
                {
                    return (null, null, quotaError);
                }

                (NodeFile resultNodeFile, FileVersionCaptureResult capture) = await UpsertNodeFileAsync(
                    request,
                    finalTarget,
                    fileManifestId,
                    ct);
                _syncChanges.StageFileChange(
                    finalTarget.Created ? SyncChangeKind.FileCreated : SyncChangeKind.FileContentUpdated,
                    resultNodeFile,
                    finalTarget.Parent.ParentNode.LayoutId);
                await _dbContext.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                _quota.RecordLogicalBytesAdded(request.UserId, addedBytes);
                if (capture.RemovedBytes > 0)
                {
                    _quota.RecordLogicalBytesRemoved(request.UserId, capture.RemovedBytes);
                }

                return (finalTarget, resultNodeFile, null);
            }
        }

        private async Task<(PutTarget? Target, WebDavPutFileResult? Error)> TryResolveAndValidateTargetAsync(WebDavPutFileRequest request, CancellationToken ct)
        {
            WebDavResolveResult existing = await ResolveExistingAsync(request, ct);
            WebDavParentResult parentResult = await ResolveParentAsync(request, ct);

            WebDavPutFileResult? preValidationFailure = TryGetExistingValidationFailure(existing)
                ?? TryGetParentValidationFailure(parentResult);
            if (preValidationFailure is not null)
            {
                return (null, preValidationFailure);
            }

            string resourceName = parentResult.ResourceName!;
            WebDavPutFileResult? nameFailure = TryGetNameValidationFailure(resourceName);
            if (nameFailure is not null)
            {
                return (null, nameFailure);
            }

            string nameKey = NameValidator.NormalizeAndGetNameKey(resourceName);

            WebDavPutFileResult? validationFailure = await TryGetFolderConflictFailureAsync(
                    userId: request.UserId,
                    parentNodeId: parentResult.ParentNode!.Id,
                    nameKey: nameKey,
                    layoutId: parentResult.ParentNode.LayoutId,
                    ct)
                ?? TryGetPreconditionFailure(existing, request);

            if (validationFailure is not null)
            {
                return (null, validationFailure);
            }

            return (new PutTarget(existing, parentResult, resourceName, nameKey, Created: !existing.Found), null);
        }

        private Task<WebDavResolveResult> ResolveExistingAsync(WebDavPutFileRequest request, CancellationToken ct)
        {
            return _pathResolver.ResolveMetadataAsync(request.UserId, request.Path, ct);
        }

        private Task<WebDavParentResult> ResolveParentAsync(WebDavPutFileRequest request, CancellationToken ct)
        {
            return _pathResolver.GetParentNodeAsync(request.UserId, request.Path, ct);
        }

        private static WebDavPutFileResult? TryGetExistingValidationFailure(WebDavResolveResult existing)
        {
            if (existing.Found && existing.IsCollection)
            {
                return Fail(WebDavPutFileError.IsCollection);
            }

            return null;
        }

        private static WebDavPutFileResult? TryGetParentValidationFailure(WebDavParentResult parentResult)
        {
            if (!parentResult.Found || parentResult.ParentNode is null || parentResult.ResourceName is null)
            {
                return Fail(WebDavPutFileError.ParentNotFound);
            }

            return null;
        }

        private static WebDavPutFileResult? TryGetNameValidationFailure(string resourceName)
        {
            if (!NameValidator.TryNormalizeAndValidate(resourceName, out _, out _))
            {
                return Fail(WebDavPutFileError.InvalidName);
            }

            return null;
        }

        private async Task<WebDavPutFileResult?> TryGetFolderConflictFailureAsync(
            Guid userId,
            Guid parentNodeId,
            string nameKey,
            Guid layoutId,
            CancellationToken ct)
        {
            bool folderExists = await _dbContext.Nodes
                .AnyAsync(n => n.ParentId == parentNodeId
                    && n.OwnerId == userId
                    && n.NameKey == nameKey
                    && n.LayoutId == layoutId
                    && n.Type == WebDavPathResolver.DefaultNodeType, ct);

            return folderExists ? Fail(WebDavPutFileError.Conflict) : null;
        }

        private static WebDavPutFileResult? TryGetPreconditionFailure(WebDavResolveResult existing, WebDavPutFileRequest request)
        {
            WebDavPreconditions preconditions = request.Preconditions ?? WebDavPreconditions.None;
            bool overwriteRejected = existing.NodeFile is not null && !request.Overwrite;
            return overwriteRejected || !preconditions.AreSatisfiedBy(existing.NodeFile)
                ? Fail(WebDavPutFileError.PreconditionFailed)
                : null;
        }

        private async Task<FileManifest> GetOrCreateFileManifestAsync(
            List<Chunk> chunks,
            byte[] fileHash,
            Guid userId,
            CancellationToken ct)
        {
            FileManifest? fileManifest = await _fileManifestService.GetReusableOwnedManifestAsync(
                fileHash,
                userId,
                cancellationToken: ct);

            if (fileManifest is not null)
            {
                await _fileManifestService.ClearGcSchedulesForManifestReferencesAsync(fileManifest.Id, ct);
                fileManifest.ResetFailedPreview();
            }
            else
            {
                fileManifest = await _fileManifestService.CreateNewFileManifestAsync(
                    chunks,
                    fileHash,
                    userId,
                    includeChunks: true,
                    cancellationToken: ct,
                    computedContentHash: fileHash);
            }

            if (fileManifest.ComputedContentHash is null)
            {
                await _dbContext.Entry(fileManifest)
                    .Collection(manifest => manifest.FileManifestChunks)
                    .LoadAsync(ct);
                _integrity.RequireValid(_dbContext, fileManifest, "webdav.put.manifest");
                foreach (FileManifestChunk manifestChunk in fileManifest.FileManifestChunks)
                {
                    _integrity.RequireValid(_dbContext, manifestChunk, "webdav.put.manifest-chunk");
                }

                if (MatchesUploadedChunks(fileManifest, chunks))
                {
                    fileManifest.ComputedContentHash = fileHash;
                    await _dbContext.SaveChangesAsync(ct);
                }
            }

            return fileManifest;
        }

        private static bool MatchesUploadedChunks(FileManifest manifest, List<Chunk> chunks)
        {
            if (manifest.FileManifestChunks.Count != chunks.Count
                || manifest.SizeBytes != chunks.Sum(chunk => chunk.PlainSizeBytes))
            {
                return false;
            }

            FileManifestChunk[] orderedChunks = [.. manifest.FileManifestChunks.OrderBy(chunk => chunk.ChunkOrder)];
            for (int index = 0; index < orderedChunks.Length; index++)
            {
                if (orderedChunks[index].ChunkOrder != index
                    || !orderedChunks[index].ChunkHash.SequenceEqual(chunks[index].Hash))
                {
                    return false;
                }
            }

            return true;
        }

        private async Task<WebDavPutFileResult?> TryPreflightKnownLengthQuotaAsync(
            WebDavPutFileRequest request,
            PutTarget target,
            CancellationToken ct)
        {
            if (request.ContentLength is not long contentLength || contentLength < 0)
            {
                return null;
            }

            try
            {
                if (target.Existing.Found)
                {
                    return null;
                }

                await _quota.EnsureCanAddKnownFileSizeAsync(request.UserId, contentLength, ct);

                return null;
            }
            catch (StorageQuotaExceededException<User>)
            {
                return Fail(WebDavPutFileError.QuotaExceeded);
            }
        }

        private async Task<(WebDavPutFileResult? Error, long AddedBytes)> TryEnsureQuotaAsync(WebDavPutFileRequest request, PutTarget target, Guid fileManifestId, CancellationToken ct)
        {
            try
            {
                if (target.Existing.Found && target.Existing.NodeFile is not null)
                {
                    long changedBytes = await _quota.EnsureCanChangeFileManifestAsync(request.UserId, target.Existing.NodeFile.Id, fileManifestId, ct);
                    return (null, changedBytes);
                }

                long addedBytes = await _quota.EnsureCanAddFileReferenceAsync(request.UserId, fileManifestId, ct);
                return (null, addedBytes);
            }
            catch (StorageQuotaExceededException<User>)
            {
                return (Fail(WebDavPutFileError.QuotaExceeded), 0);
            }
        }

        private async Task<(NodeFile NodeFile, FileVersionCaptureResult Capture)> UpsertNodeFileAsync(WebDavPutFileRequest request, PutTarget target, Guid fileManifestId, CancellationToken ct)
        {
            if (target.Existing.Found && target.Existing.NodeFile is not null)
            {
                NodeFile nodeFile = await _dbContext.NodeFiles
                    .FirstAsync(f => f.Id == target.Existing.NodeFile.Id, ct);

                FileManifest? previousManifest = await _dbContext.FileManifests
                    .AsNoTracking()
                    .FirstOrDefaultAsync(m => m.Id == nodeFile.FileManifestId, ct);

                if (previousManifest?.SizeBytes == 0)
                {
                    nodeFile.FileManifestId = fileManifestId;
                    return (nodeFile, FileVersionCaptureResult.Empty);
                }

                FileVersionCaptureResult capture = await _versions.CaptureAndUpdateManifestAsync(
                    nodeFile,
                    fileManifestId,
                    request.UserId,
                    ct);
                return (nodeFile, capture);
            }

            NodeFile createdNodeFile = new NodeFile
            {
                OwnerId = request.UserId,
                NodeId = target.Parent.ParentNode!.Id,
                FileManifestId = fileManifestId,
            };
            createdNodeFile.SetName(target.ResourceName);

            await _dbContext.NodeFiles.AddAsync(createdNodeFile, ct);
            await _dbContext.SaveChangesAsync(ct);

            createdNodeFile.OriginalNodeFileId = createdNodeFile.Id;
            return (createdNodeFile, FileVersionCaptureResult.Empty);
        }

        private async Task NotifyPutCompletedAsync(
            WebDavPutFileRequest request,
            bool created,
            int chunkCount,
            Guid nodeFileId,
            CancellationToken ct)
        {
            _logger.LogInformation(
                "WebDAV PUT: {Action} file {Path} ({ChunkCount} chunks) for user {UserId}",
                created ? "Created" : "Updated",
                request.Path,
                chunkCount,
                request.UserId);

            await _effects.RunAsync(nameof(GeneratePreviewJob), () => _scheduler.TriggerJobAsync<GeneratePreviewJob>());
            await _effects.RunAsync(nameof(GenerateFileEmbeddingsJob), () => _scheduler.TriggerJobAsync<GenerateFileEmbeddingsJob>());
            await _effects.RunAsync(nameof(ExtractFileMetadataJob), () => _scheduler.TriggerJobAsync<ExtractFileMetadataJob>());

            if (created)
            {
                await _effects.RunAsync(nameof(IEventNotificationService.NotifyFileCreatedAsync),
                () => _eventNotification.NotifyFileCreatedAsync(nodeFileId, CancellationToken.None));
            }
            else
            {
                await _effects.RunAsync(nameof(IEventNotificationService.NotifyFileUpdatedAsync),
                () => _eventNotification.NotifyFileUpdatedAsync(nodeFileId, CancellationToken.None));
            }
        }
    }
}
