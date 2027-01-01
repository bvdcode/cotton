// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Models.Enums;
using Cotton.Nodes;
using Cotton.Server.Abstractions;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Models;
using Cotton.Server.Services;
using Cotton.Topology.Abstractions;
using Cotton.Validators;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Mapster;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cotton.Server.Handlers.Nodes
{
    public record RenameNodeRequest(
        Guid UserId,
        Guid NodeId,
        string Name,
        Dictionary<string, string?>? Metadata = null) : IRequest<RenameNodeResult>;

    public class RenameNodeRequestHandler(
        CottonDbContext _dbContext,
        ISyncChangeRecorder _syncChanges,
        ILayoutMutationGate _layoutGate,
        IEventNotificationService _notifications,
        CommittedMutationEffects _effects,
        IMediator _mediator)
        : IRequestHandler<RenameNodeRequest, RenameNodeResult>
    {
        public async Task<RenameNodeResult> Handle(
            RenameNodeRequest request,
            CancellationToken ct)
        {
            bool isValidName = NameValidator.TryNormalizeAndValidate(
                request.Name,
                out _,
                out string? errorMessage);
            if (!isValidName)
            {
                return Failure(RenameNodeStatus.InvalidName, errorMessage);
            }

            NodeAccess nodeAccess = await _mediator.Send(
                new RequireNodeAccessQuery(request.UserId, request.NodeId, NodeAccessRight.Item), ct);
            Guid layoutId = await _dbContext.Nodes
                .AsNoTracking()
                .Where(x => x.Id == request.NodeId && x.OwnerId == nodeAccess.OwnerId)
                .Select(x => (Guid?)x.LayoutId)
                .SingleOrDefaultAsync(ct)
                ?? throw new EntityNotFoundException<Node>("Folder not found.");

            NodeDto nodeDto;
            await using (IAsyncDisposable layoutGate = await _layoutGate.EnterAsync(
                layoutId,
                ct))
            await using (IDbContextTransaction tx = await _dbContext.Database
                .BeginTransactionAsync(ct))
            {
                nodeAccess = await _mediator.Send(
                    new RequireNodeAccessQuery(request.UserId, request.NodeId, NodeAccessRight.Item), ct);
                Node? node = await _dbContext.Nodes
                    .Where(x => x.Id == request.NodeId
                        && x.OwnerId == nodeAccess.OwnerId)
                    .SingleOrDefaultAsync(ct);
                if (node is null)
                {
                    return Failure(RenameNodeStatus.NodeNotFound, "Node not found.");
                }

                string nameKey = NameValidator.NormalizeAndGetNameKey(request.Name);
                string? conflict = await FindNameConflictAsync(
                    node,
                    nodeAccess.OwnerId,
                    nameKey,
                    ct);
                if (conflict is not null)
                {
                    return Failure(RenameNodeStatus.NameConflict, conflict);
                }

                node.SetName(request.Name);
                node.Metadata = NodeMetadataPatch.Apply(node.Metadata, request.Metadata);
                if (node.ParentId.HasValue)
                {
                    _syncChanges.StageFolderChange(
                        SyncChangeKind.FolderRenamed,
                        node,
                        node.ParentId.Value);
                }

                await _dbContext.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                nodeDto = node.Adapt<NodeDto>();
            }

            await _effects.RunAsync(nameof(IEventNotificationService.NotifyNodeRenamedAsync),
                () => _notifications.NotifyNodeRenamedAsync(nodeAccess.OwnerId, nodeDto, CancellationToken.None));
            return new RenameNodeResult(
                RenameNodeStatus.Renamed,
                nodeDto);
        }

        private async Task<string?> FindNameConflictAsync(
            Node node,
            Guid ownerId,
            string nameKey,
            CancellationToken ct)
        {
            bool nodeExists = await _dbContext.Nodes.AnyAsync(
                x => x.ParentId == node.ParentId
                    && x.OwnerId == ownerId
                    && x.NameKey == nameKey
                    && x.LayoutId == node.LayoutId
                    && x.Type == node.Type
                    && x.Id != node.Id,
                ct);
            if (nodeExists)
            {
                return "A folder with the same name key already exists in the parent folder: " + nameKey;
            }

            if (!node.ParentId.HasValue)
            {
                return null;
            }

            bool fileExists = await _dbContext.NodeFiles.AnyAsync(
                x => x.NodeId == node.ParentId.Value
                    && x.OwnerId == ownerId
                    && x.NameKey == nameKey,
                ct);
            return fileExists
                ? "A file with the same name key already exists in the parent folder: " + nameKey
                : null;
        }

        private static RenameNodeResult Failure(
            RenameNodeStatus status,
            string? error) => new(status, Error: error);
    }
}
