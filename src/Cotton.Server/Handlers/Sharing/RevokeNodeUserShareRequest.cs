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
using Microsoft.EntityFrameworkCore.Storage;

namespace Cotton.Server.Handlers.Sharing
{
    public record RevokeNodeUserShareRequest(
        Guid ActorUserId,
        Guid NodeId,
        Guid UserId) : IRequest<bool>;

    public class RevokeNodeUserShareRequestHandler(
        CottonDbContext dbContext,
        ILayoutMutationGate layoutGate,
        IDatabaseIntegrityVerifier integrity,
        IEventNotificationService notifications,
        CommittedMutationEffects effects)
        : IRequestHandler<RevokeNodeUserShareRequest, bool>
    {
        public async Task<bool> Handle(
            RevokeNodeUserShareRequest request,
            CancellationToken ct)
        {
            NodeUserShare? existing = await dbContext.NodeUserShares
                .Include(item => item.Node)
                .SingleOrDefaultAsync(item => item.NodeId == request.NodeId
                    && item.UserId == request.UserId, ct);

            if (existing is null
                || (existing.Node.OwnerId != request.ActorUserId
                    && existing.UserId != request.ActorUserId))
            {
                return false;
            }

            await using IAsyncDisposable layoutLease = await layoutGate.EnterAsync(existing.Node.LayoutId, ct);
            await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(ct);
            NodeUserShare? share = await dbContext.NodeUserShares
                .SingleOrDefaultAsync(item => item.Id == existing.Id, ct);
            if (share is null)
            {
                await transaction.CommitAsync(ct);
                return false;
            }

            integrity.RequireValid(dbContext, share, "node-user-shares.revoke");
            dbContext.NodeUserShares.Remove(share);
            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            if (share.MountParentId.HasValue)
            {
                await effects.RunAsync(nameof(IEventNotificationService.NotifyFolderContentsChangedAsync),
                    () => notifications.NotifyFolderContentsChangedAsync(
                        share.UserId, [share.MountParentId.Value], CancellationToken.None));
            }
            return true;
        }
    }
}
