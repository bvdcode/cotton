// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Nodes;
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

namespace Cotton.Server.Handlers.Nodes
{
    public record CopyNodeCommand(Guid UserId, Guid NodeId, Guid ParentId, string? Name,
        Dictionary<string, string?>? Metadata = null) : IRequest<NodeDto>;

    public class CopyNodeCommandHandler(
        CottonDbContext _dbContext,
        IMediator _mediator,
        ILayoutMutationGate _layoutGate,
        ILayoutService _layouts,
        UserStorageQuotaService _quota,
        IEventNotificationService _events,
        ILogger<CopyNodeCommandHandler> _logger) : IRequestHandler<CopyNodeCommand, NodeDto>
    {
        public async Task<NodeDto> Handle(CopyNodeCommand request, CancellationToken ct)
        {
            NodeAccess sourceAccess = await _mediator.Send(
                new ResolveNodeAccessQuery(request.UserId, request.NodeId), ct)
                ?? throw new EntityNotFoundException<Node>("Source folder not found.");
            NodeAccess destinationAccess = await _mediator.Send(
                new RequireNodeAccessQuery(request.UserId, request.ParentId, NodeAccessRight.Content), ct);
            Node sourceSnapshot = await LoadSourceAsync(request, sourceAccess.OwnerId, ct);
            Guid destinationLayoutId = sourceAccess.OwnerId == destinationAccess.OwnerId
                ? sourceSnapshot.LayoutId
                : (await _layouts.GetOrCreateLatestUserLayoutAsync(destinationAccess.OwnerId, ct)).Id;
            Guid[] layoutIds = [sourceSnapshot.LayoutId, destinationLayoutId];
            Array.Sort(layoutIds);
            await using IAsyncDisposable firstLayoutGate = await _layoutGate.EnterAsync(layoutIds[0], ct);
            await using IAsyncDisposable secondLayoutGate = await _layoutGate.EnterAsync(layoutIds[1], ct);
            Node copy;
            await using (IAsyncDisposable quotaGate = await _quota.EnterMutationAsync(
                destinationAccess.OwnerId,
                ct))
            await using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
            {
                sourceAccess = await _mediator.Send(
                    new ResolveNodeAccessQuery(request.UserId, request.NodeId), ct)
                    ?? throw new EntityNotFoundException<Node>("Source folder not found.");
                destinationAccess = await _mediator.Send(
                    new RequireNodeAccessQuery(request.UserId, request.ParentId, NodeAccessRight.Content), ct);
                Node source = await LoadSourceAsync(request, sourceAccess.OwnerId, ct);
                Node parent = await _mediator.Send(new PrepareCopyDestinationRequest(
                    destinationAccess.OwnerId, destinationLayoutId, request.ParentId, request.Name ?? source.Name), ct);
                (copy, long addedBytes) = await _mediator.Send(new DuplicateFolderRequest(
                    source, parent, request.Name ?? source.Name, request.Metadata), ct);
                await transaction.CommitAsync(ct);
                _quota.RecordLogicalBytesAdded(destinationAccess.OwnerId, addedBytes);
            }
            try
            {
                await _events.NotifyNodeCreatedAsync(copy.Id, ct);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Copy notification failed for folder {NodeId}", copy.Id);
            }
            return copy.Adapt<NodeDto>();
        }

        private async Task<Node> LoadSourceAsync(CopyNodeCommand request, Guid ownerId, CancellationToken ct)
        {
            return await _dbContext.Nodes.AsNoTracking().SingleOrDefaultAsync(
                x => x.Id == request.NodeId && x.OwnerId == ownerId
                    && x.Type == NodeType.Default && x.ParentId != null, ct)
                ?? throw new EntityNotFoundException<Node>("Source folder not found.");
        }
    }
}
