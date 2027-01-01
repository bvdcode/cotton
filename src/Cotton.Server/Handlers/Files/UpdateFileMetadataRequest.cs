// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Files;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Models;
using Cotton.Server.Services;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Mapster;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cotton.Server.Handlers.Files
{
    public record UpdateFileMetadataRequest(
        Guid UserId,
        Guid NodeFileId,
        Dictionary<string, string?>? Patch) : IRequest<UpdateFileMetadataResult>;

    public class UpdateFileMetadataRequestHandler(
        CottonDbContext _dbContext,
        ISyncChangeRecorder _syncChanges,
        IEventNotificationService _notifications,
        ILogger<UpdateFileMetadataRequestHandler> _logger,
        ILayoutMutationGate _layoutGate,
        IMediator _mediator)
        : IRequestHandler<UpdateFileMetadataRequest, UpdateFileMetadataResult>
    {
        public async Task<UpdateFileMetadataResult> Handle(
            UpdateFileMetadataRequest request,
            CancellationToken ct)
        {
            string? validationError = ValidatePatch(request.Patch);
            if (validationError is not null)
            {
                return Failure(
                    UpdateFileMetadataStatus.InvalidPatch,
                    validationError);
            }

            NodeAccess fileAccess = await _mediator.Send(
                new RequireNodeFileAccessQuery(request.UserId, request.NodeFileId), ct);
            Guid? layoutId = await _dbContext.NodeFiles
                .AsNoTracking()
                .Where(x => x.Id == request.NodeFileId
                    && x.OwnerId == fileAccess.OwnerId
                    && x.Node.Type == NodeType.Default)
                .Select(x => (Guid?)x.Node.LayoutId)
                .SingleOrDefaultAsync(ct);
            if (layoutId is null)
            {
                return Failure(
                    UpdateFileMetadataStatus.FileNotFound,
                    "File not found.");
            }

            await using IAsyncDisposable gate = await _layoutGate.EnterAsync(layoutId.Value, ct);
            await using IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct);
            fileAccess = await _mediator.Send(
                new RequireNodeFileAccessQuery(request.UserId, request.NodeFileId), ct);
            NodeFile? nodeFile = await _dbContext.NodeFiles
                .Include(x => x.Node)
                .Include(x => x.FileManifest)
                .Where(x => x.Id == request.NodeFileId
                    && x.OwnerId == fileAccess.OwnerId)
                .SingleOrDefaultAsync(ct);
            if (nodeFile is null || nodeFile.Node.Type != NodeType.Default)
            {
                return Failure(
                    UpdateFileMetadataStatus.FileNotFound,
                    "File not found.");
            }

            Dictionary<string, string> metadata = nodeFile.Metadata is null
                ? []
                : new Dictionary<string, string>(nodeFile.Metadata);
            foreach ((string key, string? value) in request.Patch!)
            {
                metadata[key] = value!;
            }

            nodeFile.Metadata = metadata;
            _syncChanges.StageFileChange(
                SyncChangeKind.FileContentUpdated,
                nodeFile,
                nodeFile.Node.LayoutId);
            await _dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            NodeFileManifestDto file = nodeFile.Adapt<NodeFileManifestDto>();
            try
            {
                await _notifications.NotifyFileUpdatedAsync(file, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Failed to send file metadata update notification for file {NodeFileId}",
                    request.NodeFileId);
            }

            return new UpdateFileMetadataResult(
                UpdateFileMetadataStatus.Updated,
                file);
        }

        private static string? ValidatePatch(
            IReadOnlyDictionary<string, string?>? patch)
        {
            if (patch is null)
            {
                return "Metadata patch is required.";
            }

            if (patch.Keys.Any(string.IsNullOrWhiteSpace))
            {
                return "Metadata keys must be non-empty strings.";
            }

            return patch.Values.Any(value => value is null)
                ? "Metadata values must be strings."
                : null;
        }

        private static UpdateFileMetadataResult Failure(
            UpdateFileMetadataStatus status,
            string error) => new(status, Error: error);
    }
}
