// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Server.Handlers.Moves;
using EasyExtensions.AspNetCore.Exceptions;
using Cotton.Database.Models;
using Cotton.Server.Abstractions;
using Cotton.Server.Services;
using Cotton.Server.Services.WebDav;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cotton.Server.Handlers.WebDav
{
    public record WebDavMoveRequest(
        Guid UserId,
        string SourcePath,
        string DestinationPath,
        bool Overwrite = false) : IRequest<WebDavMoveResult>;

    public class WebDavMoveRequestHandler(
        CottonDbContext _dbContext,
        IMediator _mediator,
        IWebDavPathResolver _pathResolver,
        IEventNotificationService _eventNotification,
        CommittedMutationEffects _effects,
        ILayoutMutationGate _layoutGate,
        ILogger<WebDavMoveRequestHandler> _logger)
        : IRequestHandler<WebDavMoveRequest, WebDavMoveResult>
    {
        public async Task<WebDavMoveResult> Handle(WebDavMoveRequest request, CancellationToken ct)
        {
            WebDavResolveResult source = await _pathResolver.ResolveMetadataAsync(request.UserId, request.SourcePath, ct);
            if (GetSourceError(request, source) is WebDavMoveError sourceError)
            {
                return Fail(sourceError);
            }

            Guid layoutId = await _pathResolver.GetLayoutIdAsync(source, ct);
            await using IAsyncDisposable layoutGate = await _layoutGate.EnterAsync(layoutId, ct);
            await using IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct);

            source = await _pathResolver.ResolveMetadataAsync(request.UserId, request.SourcePath, ct);
            if (GetSourceError(request, source) is WebDavMoveError currentSourceError)
            {
                return Fail(currentSourceError);
            }
            if (await _pathResolver.GetLayoutIdAsync(source, ct) != layoutId)
            {
                _logger.LogDebug("WebDAV MOVE: Source layout changed during move preparation: {Path}", request.SourcePath);
                return Fail(WebDavMoveError.SourceNotFound);
            }

            WebDavParentResult destination = await _pathResolver.GetParentNodeAsync(request.UserId, request.DestinationPath, ct);
            if (destination is not { Found: true, ParentNode: Node parent, ResourceName: string name }
                || parent.LayoutId != layoutId)
            {
                _logger.LogDebug("WebDAV MOVE: Destination parent is unavailable in the locked layout: {Path}", request.DestinationPath);
                return Fail(WebDavMoveError.DestinationParentNotFound);
            }

            WebDavResolveResult existing = await _pathResolver.ResolveMetadataAsync(request.UserId, request.DestinationPath, ct);
            if (existing.IsAncestorOf(source))
            {
                _logger.LogDebug("WebDAV MOVE: Destination contains the source: {Path}", request.DestinationPath);
                return Fail(WebDavMoveError.DestinationContainsSource);
            }

            Guid? oldParentId = source.IsCollection ? source.Node?.ParentId : source.NodeFile?.NodeId;
            bool replaced;
            try
            {
                replaced = await PerformMoveAsync(request, source, parent, name, ct);
            }
            catch (DuplicateException ex)
            {
                _logger.LogDebug(ex, "WebDAV MOVE: Destination already exists: {Path}", request.DestinationPath);
                return Fail(WebDavMoveError.DestinationExists);
            }
            catch (InvalidFolderMoveException ex)
            {
                _logger.LogDebug(ex, "WebDAV MOVE: Cannot move a folder into its descendant: {Path}", request.DestinationPath);
                return Fail(WebDavMoveError.CannotMoveIntoDescendant);
            }

            await transaction.CommitAsync(ct);
            WebDavMoveResult result = new(true, !replaced,
                MovedNodeId: source.IsCollection ? source.Node?.Id : null, MovedNodeFileId: source.NodeFile?.Id);
            await NotifyAfterCommitAsync(request, result, oldParentId);
            return result;
        }

        private static WebDavMoveResult Fail(WebDavMoveError error) => new(false, false, error);

        private WebDavMoveError? GetSourceError(WebDavMoveRequest request, WebDavResolveResult source)
        {
            if (!source.Found)
            {
                _logger.LogDebug("WebDAV MOVE: Source not found: {Path}", request.SourcePath);
                return WebDavMoveError.SourceNotFound;
            }
            if (source.IsCollection && source.Node?.ParentId is null)
            {
                _logger.LogWarning("WebDAV MOVE: Attempted to move root node for user {UserId}", request.UserId);
                return WebDavMoveError.CannotMoveRoot;
            }

            return null;
        }

        private async Task NotifyAfterCommitAsync(WebDavMoveRequest request, WebDavMoveResult result, Guid? oldParentId)
        {
            _logger.LogInformation(
                "WebDAV MOVE: Moved {Source} to {Dest} for user {UserId}",
                request.SourcePath,
                request.DestinationPath,
                request.UserId);

            if (oldParentId is not Guid oldParent)
            {
                return;
            }
            if (result.MovedNodeId is Guid nodeId)
            {
                await _effects.RunAsync(nameof(IEventNotificationService.NotifyNodeMovedAsync),
                    () => _eventNotification.NotifyNodeMovedAsync(nodeId, oldParent, CancellationToken.None));
            }
            else if (result.MovedNodeFileId is Guid fileId)
            {
                await _effects.RunAsync(nameof(IEventNotificationService.NotifyFileMovedAsync),
                    () => _eventNotification.NotifyFileMovedAsync(fileId, oldParent, CancellationToken.None));
            }
        }

        private async Task<bool> PerformMoveAsync(
            WebDavMoveRequest request,
            WebDavResolveResult source,
            Node destination,
            string name,
            CancellationToken ct)
        {
            MoveOverwritePolicy overwrite = MoveOverwritePolicy.None;
            if (request.Overwrite)
            {
                overwrite = MoveOverwritePolicy.All;
            }
            if (source.IsCollection)
            {
                Node folder = await _dbContext.Nodes.SingleAsync(node => node.Id == source.Node!.Id, ct);
                return await _mediator.Send(new RelocateFolderRequest(
                    folder, destination, name, Overwrite: overwrite), ct);
            }
            NodeFile file = await _dbContext.NodeFiles.Include(file => file.Node).Include(file => file.FileManifest)
                .SingleAsync(file => file.Id == source.NodeFile!.Id, ct);
            return await _mediator.Send(new RelocateFileRequest(
                file, destination, name, Overwrite: overwrite), ct);
        }
    }
}
