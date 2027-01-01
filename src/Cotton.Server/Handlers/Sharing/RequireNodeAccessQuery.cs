// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Models;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;

namespace Cotton.Server.Handlers.Sharing
{
    public record RequireNodeAccessQuery(
        Guid ActorId,
        Guid NodeId,
        NodeAccessRight Right) : IRequest<NodeAccess>;

    public class RequireNodeAccessQueryHandler(IMediator mediator)
        : IRequestHandler<RequireNodeAccessQuery, NodeAccess>
    {
        public async Task<NodeAccess> Handle(RequireNodeAccessQuery request, CancellationToken ct)
        {
            NodeAccess? access = await mediator.Send(
                new ResolveNodeAccessQuery(request.ActorId, request.NodeId), ct);
            if (access is null)
            {
                throw new EntityNotFoundException(nameof(Node), "Folder not found.");
            }

            bool allowed = request.Right switch
            {
                NodeAccessRight.Content => access.CanChangeContent,
                NodeAccessRight.Item => access.CanChangeItem,
                _ => throw new ArgumentOutOfRangeException(nameof(request.Right)),
            };
            if (!allowed)
            {
                throw new AccessDeniedException("The requested folder operation is not permitted.");
            }

            return access;
        }
    }
}
