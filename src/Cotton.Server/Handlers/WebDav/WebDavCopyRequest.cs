// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Abstractions;
using Cotton.Server.Handlers.Files;
using Cotton.Server.Handlers.Nodes;
using Cotton.Server.Services;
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
        CommittedMutationEffects _effects,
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
                await NotifyAfterCommitAsync(request, result);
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
                if (existing.IsSameResource(source))
                {
                    _logger.LogDebug("WebDAV COPY: Source and destination are the same resource: {Path}", request.SourcePath);
                    return Fail(WebDavCopyError.CannotCopyOntoItself);
                }
                if (existing.IsAncestorOf(source))
                {
                    _logger.LogDebug("WebDAV COPY: Destination contains the source: {Path}", request.DestinationPath);
                    return Fail(WebDavCopyError.DestinationContainsSource);
                }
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
                copied = await PerformCopyAsync(source, parent, name, ct);
            }
            catch (StorageQuotaExceededException<User> ex)
            {
                _logger.LogDebug(ex, "WebDAV COPY: Quota exceeded for user {UserId}", request.UserId);
                return Fail(WebDavCopyError.QuotaExceeded);
            }
            catch (InvalidFolderCopyException ex)
            {
                _logger.LogDebug(ex, "WebDAV COPY: Cannot copy a folder into its descendant: {Path}", request.DestinationPath);
                return Fail(WebDavCopyError.CannotCopyIntoDescendant);
            }

            await transaction.CommitAsync(ct);
            _quota.RecordLogicalBytesAdded(request.UserId, copied.AddedBytes);
            return new WebDavCopyResult(true, !existing.Found, CopiedNodeId: copied.NodeId, CopiedNodeFileId: copied.FileId);
        }

        private static WebDavCopyResult Fail(WebDavCopyError error) => new(false, false, error);

        private async Task NotifyAfterCommitAsync(WebDavCopyRequest request, WebDavCopyResult result)
        {
            _logger.LogInformation(
                "WebDAV COPY: Copied {Source} to {Dest} for user {UserId}",
                request.SourcePath,
                request.DestinationPath,
                request.UserId);

            if (result.CopiedNodeId is Guid nodeId)
            {
                await _effects.RunAsync(nameof(IEventNotificationService.NotifyNodeCreatedAsync),
                    () => _eventNotification.NotifyNodeCreatedAsync(nodeId, CancellationToken.None));
            }
            else if (result.CopiedNodeFileId is Guid fileId)
            {
                await _effects.RunAsync(nameof(IEventNotificationService.NotifyFileCreatedAsync),
                    () => _eventNotification.NotifyFileCreatedAsync(fileId, CancellationToken.None));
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

        private async Task<(Guid? NodeId, Guid? FileId, long AddedBytes)> PerformCopyAsync(
            WebDavResolveResult source,
            Node destination,
            string name,
            CancellationToken ct)
        {
            if (source.IsCollection)
            {
                (Node folder, long folderBytes) = await _mediator.Send(
                    new DuplicateFolderRequest(source.Node!, destination, name), ct);
                return (folder.Id, null, folderBytes);
            }

            NodeFile sourceFile = await _dbContext.NodeFiles.Include(file => file.FileManifest)
                .SingleAsync(file => file.Id == source.NodeFile!.Id, ct);
            (NodeFile copy, long fileBytes) = await _mediator.Send(
                new DuplicateFileRequest(sourceFile, destination, name), ct);
            return (null, copy.Id, fileBytes);
        }
    }
}
