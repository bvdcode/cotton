// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Server.Handlers.Files;
using Cotton.Server.Handlers.Nodes;
using Cotton.Server.Services;
using Cotton.Server.Extensions;
using Cotton.Server.Services.WebDav;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cotton.Server.Handlers.WebDav
{
    public record WebDavCopyRequest(
        Guid UserId,
        string SourcePath,
        string DestinationPath,
        bool Overwrite = false) : IRequest<WebDavCopyResult>;

    public class WebDavCopyRequestHandler(
        CottonDbContext _dbContext,
        IMediator _mediator,
        IWebDavPathResolver _pathResolver,
        UserStorageQuotaService _quota,
        IEventNotificationService _eventNotification,
        ISyncChangeRecorder _syncChanges,
        ILayoutMutationGate _layoutGate,
        ILogger<WebDavCopyRequestHandler> _logger)
        : IRequestHandler<WebDavCopyRequest, WebDavCopyResult>
    {
        public async Task<WebDavCopyResult> Handle(WebDavCopyRequest request, CancellationToken ct)
        {
            WebDavResolveResult source = await _pathResolver.ResolveMetadataAsync(request.UserId, request.SourcePath, ct);
            if (GetSourceError(request, source) is WebDavCopyError sourceError)
            {
                return Fail(sourceError);
            }

            WebDavParentResult destination = await _pathResolver.GetParentNodeAsync(request.UserId, request.DestinationPath, ct);
            if (destination is not { Found: true, ParentNode: Node parent, ResourceName: not null })
            {
                _logger.LogDebug("WebDAV COPY: Destination parent not found: {Path}", request.DestinationPath);
                return Fail(WebDavCopyError.DestinationParentNotFound);
            }

            Guid layoutId = parent.LayoutId;
            await using IAsyncDisposable layoutGate = await _layoutGate.EnterAsync(layoutId, ct);
            WebDavCopyResult result = await CopyAsync(request, layoutId, ct);
            if (result.Success)
            {
                await NotifyCopyCompletedAsync(request, result.CopiedNodeId, result.CopiedNodeFileId, ct);
            }
            return result;
        }

        private async Task<WebDavCopyResult> CopyAsync(WebDavCopyRequest request, Guid layoutId, CancellationToken ct)
        {
            await using IAsyncDisposable quotaGate = await _quota.EnterMutationAsync(request.UserId, ct);
            await using IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct);

            WebDavResolveResult source = await _pathResolver.ResolveMetadataAsync(request.UserId, request.SourcePath, ct);
            if (GetSourceError(request, source) is WebDavCopyError sourceError)
            {
                return Fail(sourceError);
            }
            if (await _pathResolver.GetLayoutIdAsync(source, ct) != layoutId)
            {
                _logger.LogDebug("WebDAV COPY: Source layout changed during copy preparation: {Path}", request.SourcePath);
                return Fail(WebDavCopyError.SourceNotFound);
            }

            WebDavParentResult destination = await _pathResolver.GetParentNodeAsync(request.UserId, request.DestinationPath, ct);
            if (destination is not { Found: true, ParentNode: Node parent, ResourceName: string name }
                || parent.LayoutId != layoutId)
            {
                _logger.LogDebug("WebDAV COPY: Destination parent is unavailable in the locked layout: {Path}", request.DestinationPath);
                return Fail(WebDavCopyError.DestinationParentNotFound);
            }

            WebDavResolveResult existing = await _pathResolver.ResolveMetadataAsync(request.UserId, request.DestinationPath, ct);
            if (existing.Found)
            {
                if (!request.Overwrite)
                {
                    _logger.LogDebug("WebDAV COPY: Destination exists and overwrite is false: {Path}", request.DestinationPath);
                    return Fail(WebDavCopyError.DestinationExists);
                }
                await DeleteExistingDestinationAsync(request.UserId, existing, ct);
            }

            (Guid? NodeId, Guid? FileId, long AddedBytes) copied;
            try
            {
                copied = await PerformCopyAsync(request, source, parent, name, ct);
            }
            catch (StorageQuotaExceededException<User> ex)
            {
                _logger.LogDebug(ex, "WebDAV COPY: Quota exceeded for user {UserId}", request.UserId);
                return Fail(WebDavCopyError.QuotaExceeded);
            }

            await _dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            _quota.RecordLogicalBytesAdded(request.UserId, copied.AddedBytes);
            return new WebDavCopyResult(true, !existing.Found, CopiedNodeId: copied.NodeId, CopiedNodeFileId: copied.FileId);
        }

        private static WebDavCopyResult Fail(WebDavCopyError error) => new(false, false, error);

        private async Task NotifyCopyCompletedAsync(
            WebDavCopyRequest request,
            Guid? copiedNodeId,
            Guid? copiedNodeFileId,
            CancellationToken ct)
        {
            _logger.LogInformation(
                "WebDAV COPY: Copied {Source} to {Dest} for user {UserId}",
                request.SourcePath,
                request.DestinationPath,
                request.UserId);

            if (copiedNodeId.HasValue)
            {
                await _eventNotification.NotifyNodeCreatedAsync(copiedNodeId.Value, ct);
            }
            else if (copiedNodeFileId.HasValue)
            {
                await _eventNotification.NotifyFileCreatedAsync(copiedNodeFileId.Value, ct);
            }
        }

        private WebDavCopyError? GetSourceError(WebDavCopyRequest request, WebDavResolveResult source)
        {
            if (!source.Found)
            {
                _logger.LogDebug("WebDAV COPY: Source not found: {Path}", request.SourcePath);
                return WebDavCopyError.SourceNotFound;
            }
            if (source.IsCollection && source.Node?.ParentId is null)
            {
                _logger.LogWarning("WebDAV COPY: Attempted to copy root node for user {UserId}", request.UserId);
                return WebDavCopyError.CannotCopyRoot;
            }

            return null;
        }

        private async Task DeleteExistingDestinationAsync(Guid userId, WebDavResolveResult destination, CancellationToken ct)
        {
            if (destination.IsCollection && destination.Node is not null)
            {
                await _mediator.Send(new DeleteNodeQuery(userId, destination.Node.Id, skipTrash: false), ct);
                return;
            }

            if (destination.NodeFile is not null)
            {
                await _mediator.Send(new DeleteFileQuery(userId, destination.NodeFile.Id, skipTrash: false), ct);
            }
        }

        private async Task<(Guid? NodeId, Guid? NodeFileId, long AddedBytes)> PerformCopyAsync(
            WebDavCopyRequest request,
            WebDavResolveResult sourceResult,
            Node destination,
            string name,
            CancellationToken ct)
        {
            if (sourceResult.IsCollection && sourceResult.Node is not null)
            {
                var (newNodeId, addedBytes) = await CopyNodeRecursivelyAsync(
                    sourceResult.Node.Id,
                    destination,
                    name,
                    request.UserId,
                    destination.LayoutId,
                    ct);
                return (newNodeId, null, addedBytes);
            }

            if (sourceResult.NodeFile is not null)
            {
                long addedBytes = await _quota.EnsureCanAddFileReferenceAsync(request.UserId, sourceResult.NodeFile.FileManifestId, ct);

                NodeFile newNodeFile = new NodeFile
                {
                    OwnerId = request.UserId,
                    NodeId = destination.Id,
                    FileManifestId = sourceResult.NodeFile.FileManifestId,
                };
                newNodeFile.SetName(name);
                FileManifest manifest = await _dbContext.FileManifests.SingleAsync(
                    item => item.Id == newNodeFile.FileManifestId, ct);
                manifest.ResetFailedPreview();

                await _dbContext.NodeFiles.AddAsync(newNodeFile, ct);
                await _dbContext.SaveChangesAsync(ct);
                newNodeFile.OriginalNodeFileId = newNodeFile.Id;
                _syncChanges.StageFileChange(
                    SyncChangeKind.FileCreated,
                    newNodeFile,
                    destination.LayoutId);
                return (null, newNodeFile.Id, addedBytes);
            }

            return (null, null, 0);
        }

        private async Task<(Guid NodeId, long AddedBytes)> CopyNodeRecursivelyAsync(
            Guid sourceNodeId,
            Node destParent,
            string newName,
            Guid userId,
            Guid layoutId,
            CancellationToken ct)
        {
            Node sourceNode = await _dbContext.Nodes
                .AsNoTracking()
                .FirstAsync(n => n.Id == sourceNodeId, ct);

            // Create new node
            Node newNode = new Node
            {
                OwnerId = userId,
                Type = sourceNode.Type,
                LayoutId = layoutId
            };
            newNode.SetParent(destParent, sourceNode.Type);
            newNode.SetName(newName);

            await _dbContext.Nodes.AddAsync(newNode, ct);
            _syncChanges.StageFolderChange(SyncChangeKind.FolderCreated, newNode, destParent.Id);
            await _dbContext.SaveChangesAsync(ct);

            long addedBytes = 0;

            // Copy child nodes
            List<Node> childNodes = await _dbContext.Nodes
                .AsNoTracking()
                .Where(n => n.ParentId == sourceNodeId
                    && n.OwnerId == userId
                    && n.LayoutId == layoutId
                    && n.Type == sourceNode.Type)
                .ToListAsync(ct);

            foreach (Node? child in childNodes)
            {
                var (_, childAddedBytes) = await CopyNodeRecursivelyAsync(child.Id, newNode, child.Name, userId, layoutId, ct);
                addedBytes += childAddedBytes;
            }

            // Copy files
            List<NodeFile> childFiles = await _dbContext.NodeFiles
                .AsNoTracking()
                .Where(f => f.NodeId == sourceNodeId && f.OwnerId == userId)
                .ToListAsync(ct);

            foreach (NodeFile? file in childFiles)
            {
                addedBytes += await _quota.EnsureCanAddFileReferenceAsync(userId, file.FileManifestId, ct);

                NodeFile newFile = new NodeFile
                {
                    OwnerId = userId,
                    NodeId = newNode.Id,
                    FileManifestId = file.FileManifestId
                };
                newFile.SetName(file.Name);

                await _dbContext.NodeFiles.AddAsync(newFile, ct);
                newFile.OriginalNodeFileId = newFile.Id;
                _syncChanges.StageFileChange(SyncChangeKind.FileCreated, newFile, layoutId);
            }

            return (newNode.Id, addedBytes);
        }
    }
}
