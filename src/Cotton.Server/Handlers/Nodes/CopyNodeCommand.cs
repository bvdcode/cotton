// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Nodes;
using Cotton.Server.Services;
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
        UserStorageQuotaService _quota,
        IEventNotificationService _events,
        ILogger<CopyNodeCommandHandler> _logger) : IRequestHandler<CopyNodeCommand, NodeDto>
    {
        public async Task<NodeDto> Handle(CopyNodeCommand request, CancellationToken ct)
        {
            Node source = await LoadSourceAsync(request, ct);
            await using IAsyncDisposable gate = await _layoutGate.EnterAsync(source.LayoutId, ct);
            Node copy;
            await using (IAsyncDisposable quotaGate = await _quota.EnterMutationAsync(request.UserId, ct))
            await using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
            {
                source = await LoadSourceAsync(request, ct);
                Node parent = await _mediator.Send(new PrepareCopyDestinationRequest(
                    request.UserId, source.LayoutId, request.ParentId, request.Name ?? source.Name), ct);
                (copy, long addedBytes) = await _mediator.Send(new DuplicateFolderRequest(
                    source, parent, request.Name ?? source.Name, request.Metadata), ct);
                await transaction.CommitAsync(ct);
                _quota.RecordLogicalBytesAdded(request.UserId, addedBytes);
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

        private async Task<Node> LoadSourceAsync(CopyNodeCommand request, CancellationToken ct)
        {
            return await _dbContext.Nodes.AsNoTracking().SingleOrDefaultAsync(
                x => x.Id == request.NodeId && x.OwnerId == request.UserId
                    && x.Type == NodeType.Default && x.ParentId != null, ct)
                ?? throw new EntityNotFoundException<Node>("Source folder not found.");
        }
    }
}
