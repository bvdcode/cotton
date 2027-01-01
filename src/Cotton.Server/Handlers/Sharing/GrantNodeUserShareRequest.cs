// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Server.Extensions;
using Cotton.Server.Models.Dto;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Topology.Abstractions;
using Cotton.Validators;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cotton.Server.Handlers.Sharing
{
    public record GrantNodeUserShareRequest(
        Guid OwnerUserId,
        Guid NodeId,
        string Username,
        NodeUserSharePermission Permission) : IRequest<NodeUserShareDto>;

    public class GrantNodeUserShareRequestHandler(
        CottonDbContext dbContext,
        ILayoutMutationGate layoutGate,
        ILayoutService layouts,
        IMediator mediator,
        IDatabaseIntegrityVerifier integrity,
        INotificationsProvider notifications,
        CommittedMutationEffects effects,
        ILogger<GrantNodeUserShareRequestHandler> logger)
        : IRequestHandler<GrantNodeUserShareRequest, NodeUserShareDto>
    {
        public async Task<NodeUserShareDto> Handle(
            GrantNodeUserShareRequest request,
            CancellationToken ct)
        {
            if (!UsernameValidator.TryNormalizeAndValidate(
                request.Username,
                out string username,
                out string error))
            {
                throw new BadRequestException(error);
            }

            (NodeUserShare share, bool created) = await GrantAsync(request, username, ct);
            if (created)
            {
                await effects.RunAsync(nameof(MountInRecipientRootAsync),
                    () => MountInRecipientRootAsync(share.UserId, share.NodeId));
                await NotifyRecipientAsync(share);
            }
            return NodeShareDtoMapper.ToDto(share);
        }

        private async Task<(NodeUserShare Share, bool Created)> GrantAsync(
            GrantNodeUserShareRequest request,
            string username,
            CancellationToken ct)
        {
            Node node = await dbContext.Nodes
                .AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == request.NodeId
                    && item.OwnerId == request.OwnerUserId
                    && item.Type == NodeType.Default, ct)
                ?? throw new EntityNotFoundException<Node>("Folder not found.");
            if (node.ParentId is null)
            {
                throw new BadRequestException("A storage root cannot be shared.");
            }

            await using IAsyncDisposable layoutLease = await layoutGate.EnterAsync(node.LayoutId, ct);
            await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(ct);
            Node currentNode = await dbContext.Nodes
                .Include(item => item.Owner)
                .SingleOrDefaultAsync(item => item.Id == request.NodeId
                    && item.OwnerId == request.OwnerUserId
                    && item.LayoutId == node.LayoutId
                    && item.Type == NodeType.Default, ct)
                ?? throw new EntityNotFoundException<Node>("Folder not found.");
            if (currentNode.ParentId is null)
            {
                throw new BadRequestException("A storage root cannot be shared.");
            }
            integrity.RequireValid(dbContext, currentNode, "node-user-shares.grant-target");

            User recipient = await dbContext.Users
                .SingleOrDefaultAsync(item => item.Username == username, ct)
                ?? throw new EntityNotFoundException<User>("User not found.");
            if (recipient.Id == request.OwnerUserId)
            {
                throw new BadRequestException("A folder cannot be shared with its owner.");
            }

            NodeUserShare? share = await dbContext.NodeUserShares
                .Include(item => item.Node)
                    .ThenInclude(item => item.Owner)
                .Include(item => item.User)
                .SingleOrDefaultAsync(item => item.NodeId == currentNode.Id && item.UserId == recipient.Id, ct);
            bool created = share is null;
            if (share is null)
            {
                share = new NodeUserShare
                {
                    NodeId = currentNode.Id,
                    UserId = recipient.Id,
                    Permission = request.Permission,
                    Node = currentNode,
                    User = recipient,
                };
                await dbContext.NodeUserShares.AddAsync(share, ct);
            }
            else
            {
                integrity.RequireValid(dbContext, share, "node-user-shares.grant-existing");
                share.Permission = request.Permission;
            }

            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return (share, created);
        }

        private async Task MountInRecipientRootAsync(Guid userId, Guid nodeId)
        {
            Layout layout = await layouts.GetOrCreateLatestUserLayoutAsync(userId);
            Node root = await layouts.GetOrCreateRootNodeAsync(layout.Id, userId, NodeType.Default);
            await mediator.Send(new MountSharedNodeRequest(userId, nodeId, root.Id, Name: null));
        }

        private async Task NotifyRecipientAsync(NodeUserShare share)
        {
            try
            {
                await notifications.SendFolderSharedNotificationAsync(
                    share.UserId,
                    share.NodeId,
                    share.Node.Name,
                    share.Node.Owner.Username);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to notify user {UserId} about shared folder {NodeId}.", share.UserId, share.NodeId);
            }
        }
    }
}
