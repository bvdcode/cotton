// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Models;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;

namespace Cotton.Server.Handlers.Sharing
{
    public record RequireNodeFileAccessQuery(Guid ActorId, Guid NodeFileId) : IRequest<NodeAccess>;

    public class RequireNodeFileAccessQueryHandler(IMediator mediator)
        : IRequestHandler<RequireNodeFileAccessQuery, NodeAccess>
    {
        public async Task<NodeAccess> Handle(RequireNodeFileAccessQuery request, CancellationToken ct)
        {
            NodeAccess? access = await mediator.Send(
                new ResolveNodeFileAccessQuery(request.ActorId, request.NodeFileId), ct);
            if (access is null)
            {
                throw new EntityNotFoundException(nameof(NodeFile), "File not found.");
            }

            if (!access.CanChangeContent)
            {
                throw new AccessDeniedException("The requested file operation is not permitted.");
            }

            return access;
        }
    }
}
