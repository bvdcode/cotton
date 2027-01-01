// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Server.Handlers.Nodes;
using Cotton.Files;
using Cotton.Server.Services;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Models;
using Cotton.Topology.Abstractions;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Mapster;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cotton.Server.Handlers.Files
{
    public record CopyFileCommand(Guid UserId, Guid FileId, Guid ParentId, string? Name, bool Overwrite,
        Dictionary<string, string?>? Metadata = null)
        : IRequest<NodeFileManifestDto>;

    public class CopyFileCommandHandler(
        CottonDbContext _dbContext,
        IMediator _mediator,
        ILayoutMutationGate _layoutGate,
        ILayoutService _layouts,
        UserStorageQuotaService _quota,
        IEventNotificationService _events,
        ILogger<CopyFileCommandHandler> _logger) : IRequestHandler<CopyFileCommand, NodeFileManifestDto>
    {
        public async Task<NodeFileManifestDto> Handle(CopyFileCommand request, CancellationToken ct)
        {
            NodeAccess sourceAccess = await _mediator.Send(
                new ResolveNodeFileAccessQuery(request.UserId, request.FileId), ct)
                ?? throw new EntityNotFoundException<NodeFile>("Source file not found.");
            NodeAccess destinationAccess = await _mediator.Send(
                new RequireNodeAccessQuery(request.UserId, request.ParentId, NodeAccessRight.Content), ct);
            Guid sourceLayoutId = await _dbContext.NodeFiles.AsNoTracking()
                .Where(x => x.Id == request.FileId && x.OwnerId == sourceAccess.OwnerId && x.Node.Type == NodeType.Default)
                .Select(x => (Guid?)x.Node.LayoutId).SingleOrDefaultAsync(ct)
                ?? throw new EntityNotFoundException<NodeFile>("Source file not found.");
            Guid destinationLayoutId = sourceAccess.OwnerId == destinationAccess.OwnerId
                ? sourceLayoutId
                : (await _layouts.GetOrCreateLatestUserLayoutAsync(destinationAccess.OwnerId, ct)).Id;
            Guid[] layoutIds = [sourceLayoutId, destinationLayoutId];
            Array.Sort(layoutIds);
            await using IAsyncDisposable firstLayoutGate = await _layoutGate.EnterAsync(layoutIds[0], ct);
            await using IAsyncDisposable secondLayoutGate = await _layoutGate.EnterAsync(layoutIds[1], ct);
            NodeFile copy;
            await using (IAsyncDisposable quotaGate = await _quota.EnterMutationAsync(
                destinationAccess.OwnerId,
                ct))
            await using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
            {
                sourceAccess = await _mediator.Send(
                    new ResolveNodeFileAccessQuery(request.UserId, request.FileId), ct)
                    ?? throw new EntityNotFoundException<NodeFile>("Source file not found.");
                destinationAccess = await _mediator.Send(
                    new RequireNodeAccessQuery(request.UserId, request.ParentId, NodeAccessRight.Content), ct);
                NodeFile source = await _dbContext.NodeFiles.Include(x => x.FileManifest)
                    .SingleOrDefaultAsync(x => x.Id == request.FileId && x.OwnerId == sourceAccess.OwnerId
                        && x.Node.Type == NodeType.Default && x.Node.LayoutId == sourceLayoutId, ct)
                    ?? throw new EntityNotFoundException<NodeFile>("Source file not found.");
                Node parent = await _mediator.Send(new PrepareCopyDestinationRequest(
                    destinationAccess.OwnerId, destinationLayoutId, request.ParentId, request.Name ?? source.Name,
                    request.Overwrite, source.Id), ct);
                (copy, long addedBytes) = await _mediator.Send(new DuplicateFileRequest(
                    source, parent, request.Name ?? source.Name, request.Metadata), ct);
                await transaction.CommitAsync(ct);
                _quota.RecordLogicalBytesAdded(destinationAccess.OwnerId, addedBytes);
            }
            try
            {
                await _events.NotifyFileCreatedAsync(copy.Id, ct);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Copy notification failed for file {FileId}", copy.Id);
            }
            return copy.Adapt<NodeFileManifestDto>();
        }
    }
}
