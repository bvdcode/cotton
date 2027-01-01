// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Services;
using Cotton.Server.Models;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;

namespace Cotton.Server.Handlers.Nodes
{
    public record DeleteNodeRequest(
        Guid UserId,
        Guid NodeId,
        bool SkipTrash,
        bool OnlyIfEmpty = false) : IRequest<DeletedItem>;

    public class DeleteNodeRequestHandler(
        IMediator _mediator,
        IEventNotificationService _notifications,
        CommittedMutationEffects _effects)
        : IRequestHandler<DeleteNodeRequest, DeletedItem>
    {
        public async Task<DeletedItem> Handle(DeleteNodeRequest request, CancellationToken ct)
        {
            IReadOnlyDictionary<Guid, Guid[]> mountParents = await _mediator.Send(
                new ResolveMountParentsQuery([request.NodeId]), ct);
            DeletedItem deleted = await _mediator.Send(
                new DeleteNodeQuery(request.UserId, request.NodeId, request.SkipTrash, request.OnlyIfEmpty),
                ct);
            await _effects.RunAsync(nameof(IEventNotificationService.NotifyNodeDeletedAsync),
                () => _notifications.NotifyNodeDeletedAsync(
                    deleted.OwnerId, request.NodeId, deleted.ParentNodeId, CancellationToken.None));
            await _effects.RunAsync(nameof(MountParentNotificationExtensions.NotifyMountParentsChangedAsync),
                () => _notifications.NotifyMountParentsChangedAsync(mountParents));
            return deleted;
        }
    }
}
