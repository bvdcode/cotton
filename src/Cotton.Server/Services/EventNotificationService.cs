// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Files;
using Cotton.Nodes;
using Cotton.Database;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Hubs;
using Cotton.Server.Models.Dto;
using EasyExtensions.Mediator;
using Mapster;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Cotton.Database.Models;

namespace Cotton.Server.Services
{
    public class EventNotificationService(
        IHubContext<EventHub> _hubContext,
        CottonDbContext _dbContext,
        IMediator _mediator) : IEventNotificationService
    {
        public async Task NotifyFileCreatedAsync(Guid nodeFileId, CancellationToken ct = default)
        {
            NodeFile? nodeFile = await _dbContext.NodeFiles
                .Include(x => x.FileManifest)
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == nodeFileId, ct);

            if (nodeFile is not null)
            {
                NodeFileManifestDto dto = nodeFile.Adapt<NodeFileManifestDto>();
                await NotifyFileCreatedAsync(dto, ct);
            }
        }

        public async Task NotifyFileCreatedAsync(NodeFileManifestDto file, CancellationToken ct = default)
        {
            await _hubContext.Clients.User(file.OwnerId.ToString()).SendAsync("FileCreated", file, ct);
            await NotifyParticipantsAsync(file.OwnerId, [file.NodeId], ct);
        }

        public async Task NotifyFileUpdatedAsync(Guid nodeFileId, CancellationToken ct = default)
        {
            NodeFile? nodeFile = await _dbContext.NodeFiles
                .Include(x => x.FileManifest)
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == nodeFileId, ct);

            if (nodeFile is not null)
            {
                NodeFileManifestDto dto = nodeFile.Adapt<NodeFileManifestDto>();
                await NotifyFileUpdatedAsync(dto, ct);
            }
        }

        public async Task NotifyFileUpdatedAsync(NodeFileManifestDto file, CancellationToken ct = default)
        {
            await _hubContext.Clients.User(file.OwnerId.ToString()).SendAsync("FileUpdated", file, ct);
            await NotifyParticipantsAsync(file.OwnerId, [file.NodeId], ct);
        }

        public async Task NotifyFileDeletedAsync(
            Guid userId,
            Guid nodeFileId,
            Guid? parentNodeId,
            CancellationToken ct = default)
        {
            NodeFileDeletedEventDto payload = new NodeFileDeletedEventDto(nodeFileId, parentNodeId);
            await _hubContext.Clients.User(userId.ToString()).SendAsync("FileDeleted", payload, ct);
            await NotifyParticipantsAsync(userId, FolderIds(parentNodeId), ct);
        }

        public async Task NotifyFileMovedAsync(Guid nodeFileId, Guid oldParentId, CancellationToken ct = default)
        {
            NodeFile? nodeFile = await _dbContext.NodeFiles
                .Include(x => x.FileManifest)
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == nodeFileId, ct);

            if (nodeFile is not null)
            {
                NodeFileManifestDto dto = nodeFile.Adapt<NodeFileManifestDto>();
                NodeFileMovedEventDto payload = new NodeFileMovedEventDto(dto, oldParentId, nodeFile.NodeId);
                await _hubContext.Clients.User(nodeFile.OwnerId.ToString()).SendAsync("FileMoved", payload, ct);
                await NotifyParticipantsAsync(nodeFile.OwnerId, [oldParentId, nodeFile.NodeId], ct);
            }
        }

        public async Task NotifyFileRenamedAsync(Guid nodeFileId, CancellationToken ct = default)
        {
            NodeFile? nodeFile = await _dbContext.NodeFiles
                .Include(x => x.FileManifest)
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == nodeFileId, ct);

            if (nodeFile is not null)
            {
                NodeFileManifestDto dto = nodeFile.Adapt<NodeFileManifestDto>();
                await NotifyFileRenamedAsync(dto, ct);
            }
        }

        public async Task NotifyFileRenamedAsync(NodeFileManifestDto file, CancellationToken ct = default)
        {
            await _hubContext.Clients.User(file.OwnerId.ToString()).SendAsync("FileRenamed", file, ct);
            await NotifyParticipantsAsync(file.OwnerId, [file.NodeId], ct);
        }

        public async Task NotifyFileRestoredAsync(
            Guid userId,
            Guid nodeFileId,
            NodeFileManifestDto? file,
            CancellationToken ct = default)
        {
            object payload = file is not null
                ? file
                : new { id = nodeFileId };
            await _hubContext.Clients.User(userId.ToString()).SendAsync("FileRestored", payload, ct);
            await NotifyParticipantsAsync(userId, FolderIds(file?.NodeId), ct);
        }

        public async Task NotifyNodeCreatedAsync(Guid nodeId, CancellationToken ct = default)
        {
            Node? node = await _dbContext.Nodes
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == nodeId, ct);

            if (node is not null)
            {
                NodeDto dto = node.Adapt<NodeDto>();
                await NotifyNodeCreatedAsync(node.OwnerId, dto, ct);
            }
        }

        public async Task NotifyNodeCreatedAsync(Guid userId, NodeDto node, CancellationToken ct = default)
        {
            await _hubContext.Clients.User(userId.ToString()).SendAsync("NodeCreated", node, ct);
            await NotifyParticipantsAsync(userId, FolderIds(node.Id, node.ParentId), ct);
        }

        public async Task NotifyNodeDeletedAsync(
            Guid userId,
            Guid nodeId,
            Guid? parentNodeId,
            CancellationToken ct = default)
        {
            NodeDeletedEventDto payload = new NodeDeletedEventDto(nodeId, parentNodeId);
            await _hubContext.Clients.User(userId.ToString()).SendAsync("NodeDeleted", payload, ct);
            await NotifyParticipantsAsync(userId, FolderIds(nodeId, parentNodeId), ct);
        }

        public async Task NotifyNodeMovedAsync(Guid nodeId, Guid oldParentId, CancellationToken ct = default)
        {
            Node? node = await _dbContext.Nodes
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == nodeId, ct);

            if (node is not null && node.ParentId.HasValue)
            {
                NodeDto dto = node.Adapt<NodeDto>();
                NodeMovedEventDto payload = new NodeMovedEventDto(dto, oldParentId, node.ParentId.Value);
                await _hubContext.Clients.User(node.OwnerId.ToString()).SendAsync("NodeMoved", payload, ct);
                await NotifyParticipantsAsync(node.OwnerId, [node.Id, oldParentId, node.ParentId.Value], ct);
            }
        }

        public async Task NotifyNodeRenamedAsync(Guid nodeId, CancellationToken ct = default)
        {
            Node? node = await _dbContext.Nodes
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == nodeId, ct);

            if (node is not null)
            {
                NodeDto dto = node.Adapt<NodeDto>();
                await NotifyNodeRenamedAsync(node.OwnerId, dto, ct);
            }
        }

        public async Task NotifyNodeRenamedAsync(Guid userId, NodeDto node, CancellationToken ct = default)
        {
            await _hubContext.Clients.User(userId.ToString()).SendAsync("NodeRenamed", node, ct);
            await NotifyParticipantsAsync(userId, FolderIds(node.Id, node.ParentId), ct);
        }

        public async Task NotifyNodeMetadataUpdatedAsync(Guid userId, NodeDto node, CancellationToken ct = default)
        {
            await _hubContext.Clients.User(userId.ToString()).SendAsync("NodeMetadataUpdated", node, ct);
            await NotifyParticipantsAsync(userId, FolderIds(node.Id, node.ParentId), ct);
        }

        public async Task NotifyNodeRestoredAsync(
            Guid userId,
            Guid nodeId,
            NodeDto? node,
            CancellationToken ct = default)
        {
            object payload = node is not null
                ? node
                : new { id = nodeId };
            await _hubContext.Clients.User(userId.ToString()).SendAsync("NodeRestored", payload, ct);
            await NotifyParticipantsAsync(userId, FolderIds(nodeId, node?.ParentId), ct);
        }

        public async Task NotifyFolderContentsChangedAsync(
            Guid ownerId,
            IReadOnlyCollection<Guid> folderIds,
            CancellationToken ct = default)
        {
            await SendFolderContentsChangedAsync(ownerId, folderIds, ct);
            await NotifyParticipantsAsync(ownerId, folderIds, ct);
        }

        private async Task NotifyParticipantsAsync(
            Guid ownerId,
            IReadOnlyCollection<Guid> folderIds,
            CancellationToken ct)
        {
            IReadOnlyDictionary<Guid, IReadOnlyCollection<Guid>> participants = await _mediator.Send(
                new ResolveFolderParticipantsQuery(ownerId, folderIds), ct);
            foreach ((Guid userId, IReadOnlyCollection<Guid> visibleFolderIds) in participants)
            {
                await SendFolderContentsChangedAsync(userId, visibleFolderIds, ct);
            }
        }

        private Task SendFolderContentsChangedAsync(
            Guid userId,
            IReadOnlyCollection<Guid> folderIds,
            CancellationToken ct)
        {
            FolderContentsChangedEventDto payload = new(folderIds);
            return _hubContext.Clients.User(userId.ToString()).SendAsync("FolderContentsChanged", payload, ct);
        }

        private static Guid[] FolderIds(params Guid?[] ids) => [.. ids.OfType<Guid>()];
    }
}
