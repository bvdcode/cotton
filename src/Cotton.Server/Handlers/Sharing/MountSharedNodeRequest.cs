// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Server.Helpers;
using Cotton.Server.Models.Dto;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Validators;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cotton.Server.Handlers.Sharing
{
    public record MountSharedNodeRequest(
        Guid UserId,
        Guid NodeId,
        Guid ParentId,
        string? Name) : IRequest<ReceivedNodeShareDto>;

    public class MountSharedNodeRequestHandler(
        CottonDbContext dbContext,
        ILayoutMutationGate layoutGate,
        IDatabaseIntegrityVerifier integrity,
        IEventNotificationService notifications,
        CommittedMutationEffects effects)
        : IRequestHandler<MountSharedNodeRequest, ReceivedNodeShareDto>
    {
        public async Task<ReceivedNodeShareDto> Handle(MountSharedNodeRequest request, CancellationToken ct)
        {
            Guid sharedLayoutId = await FindShare(request)
                .Select(item => (Guid?)item.Node.LayoutId)
                .SingleOrDefaultAsync(ct)
                ?? throw new EntityNotFoundException<Node>("Shared folder not found.");
            Guid parentLayoutId = await FindParent(request)
                .Select(node => (Guid?)node.LayoutId)
                .SingleOrDefaultAsync(ct)
                ?? throw new EntityNotFoundException<Node>("Destination folder not found.");
            Guid[] layoutIds = [sharedLayoutId, parentLayoutId];
            Array.Sort(layoutIds);
            await using IAsyncDisposable firstLayoutGate = await layoutGate.EnterAsync(layoutIds[0], ct);
            await using IAsyncDisposable secondLayoutGate = await layoutGate.EnterAsync(layoutIds[1], ct);
            await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(ct);
            NodeUserShare share = await FindShare(request)
                .Include(item => item.Node)
                    .ThenInclude(node => node.Owner)
                .Include(item => item.User)
                .SingleOrDefaultAsync(ct)
                ?? throw new EntityNotFoundException<Node>("Shared folder not found.");
            integrity.RequireValid(dbContext, share, "node-user-shares.mount");
            Node parent = await FindParent(request).SingleOrDefaultAsync(ct)
                ?? throw new EntityNotFoundException<Node>("Destination folder not found.");

            Guid? previousParentId = share.MountParentId;
            share.MountName = await ResolveNameAsync(request, share, ct);
            share.MountParentId = parent.Id;
            share.MountParent = parent;
            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            Guid[] changedFolderIds = previousParentId.HasValue && previousParentId != parent.Id
                ? [previousParentId.Value, parent.Id]
                : [parent.Id];
            await effects.RunAsync(nameof(IEventNotificationService.NotifyFolderContentsChangedAsync),
                () => notifications.NotifyFolderContentsChangedAsync(
                    request.UserId, changedFolderIds, CancellationToken.None));
            return NodeShareDtoMapper.ToReceivedDto(share);
        }

        private IQueryable<NodeUserShare> FindShare(MountSharedNodeRequest request)
            => dbContext.NodeUserShares.Where(item => item.NodeId == request.NodeId
                && item.UserId == request.UserId
                && item.Node.Type == NodeType.Default
                && item.Node.Layout.IsActive);

        private IQueryable<Node> FindParent(MountSharedNodeRequest request)
            => dbContext.Nodes.Where(node => node.Id == request.ParentId
                && node.OwnerId == request.UserId
                && node.Type == NodeType.Default
                && node.Layout.IsActive);

        private async Task<string> ResolveNameAsync(
            MountSharedNodeRequest request,
            NodeUserShare share,
            CancellationToken ct)
        {
            HashSet<string> occupiedKeys = await FolderNames.ReadOccupiedKeysAsync(
                dbContext, request.ParentId, request.UserId, ct);
            List<string> mountedNames = await dbContext.NodeUserShares
                .Where(item => item.MountParentId == request.ParentId
                    && item.Id != share.Id
                    && item.MountName != null)
                .Select(item => item.MountName!)
                .ToListAsync(ct);
            occupiedKeys.UnionWith(mountedNames.Select(NameValidator.GetNameKey));
            if (request.Name is null)
            {
                return FolderNames.FindFree(share.MountName ?? share.Node.Name, occupiedKeys);
            }

            if (!NameValidator.TryNormalizeAndValidate(request.Name, out string name, out string error))
            {
                throw new BadRequestException(error);
            }
            string nameKey = NameValidator.GetNameKey(name);
            if (occupiedKeys.Contains(nameKey))
            {
                throw new DuplicateException(nameKey);
            }
            return name;
        }
    }
}
