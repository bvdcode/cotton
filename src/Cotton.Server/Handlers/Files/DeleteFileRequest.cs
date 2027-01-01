// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Services;
using Cotton.Server.Models;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;

namespace Cotton.Server.Handlers.Files
{
    public record DeleteFileRequest(
        Guid UserId,
        Guid NodeFileId,
        bool SkipTrash,
        string? ExpectedETag = null) : IRequest<DeletedItem>;

    public class DeleteFileRequestHandler(
        IMediator _mediator,
        IEventNotificationService _notifications,
        CommittedMutationEffects _effects)
        : IRequestHandler<DeleteFileRequest, DeletedItem>
    {
        public async Task<DeletedItem> Handle(DeleteFileRequest request, CancellationToken ct)
        {
            DeletedItem deleted = await _mediator.Send(
                new DeleteFileQuery(
                    request.UserId,
                    request.NodeFileId,
                    request.SkipTrash,
                    request.ExpectedETag),
                ct);
            await _effects.RunAsync(nameof(IEventNotificationService.NotifyFileDeletedAsync),
                () => _notifications.NotifyFileDeletedAsync(
                    deleted.OwnerId, request.NodeFileId, deleted.ParentNodeId, CancellationToken.None));
            return deleted;
        }
    }
}
