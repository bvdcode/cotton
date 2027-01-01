// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Abstractions;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Sharing
{
    public record UnmountSharedNodeRequest(Guid UserId, Guid NodeId) : IRequest<bool>;

    public class UnmountSharedNodeRequestHandler(
        CottonDbContext dbContext,
        ILayoutMutationGate layoutGate,
        IDatabaseIntegrityVerifier integrity,
        IEventNotificationService notifications,
        CommittedMutationEffects effects)
        : IRequestHandler<UnmountSharedNodeRequest, bool>
    {
        public async Task<bool> Handle(UnmountSharedNodeRequest request, CancellationToken ct)
        {
            IQueryable<NodeUserShare> mounted = dbContext.NodeUserShares.Where(item => item.NodeId == request.NodeId
                && item.UserId == request.UserId
                && item.MountParentId != null);
            Guid? layoutId = await mounted.Select(item => (Guid?)item.Node.LayoutId).SingleOrDefaultAsync(ct);
            if (layoutId is null)
            {
                return false;
            }

            await using IAsyncDisposable layoutLease = await layoutGate.EnterAsync(layoutId.Value, ct);
            NodeUserShare? share = await mounted.SingleOrDefaultAsync(ct);
            if (share is null)
            {
                return false;
            }

            integrity.RequireValid(dbContext, share, "node-user-shares.unmount");
            Guid parentId = share.MountParentId!.Value;
            share.MountParentId = null;
            share.MountName = null;
            await dbContext.SaveChangesAsync(ct);
            await effects.RunAsync(nameof(IEventNotificationService.NotifyFolderContentsChangedAsync),
                () => notifications.NotifyFolderContentsChangedAsync(
                    request.UserId, [parentId], CancellationToken.None));
            return true;
        }
    }
}
