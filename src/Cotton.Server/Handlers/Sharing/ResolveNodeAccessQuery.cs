// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Models;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;

namespace Cotton.Server.Handlers.Sharing
{
    public record ResolveNodeAccessQuery(Guid ActorId, Guid NodeId) : IRequest<NodeAccess?>;

    public class ResolveNodeAccessQueryHandler(IMediator mediator) : IRequestHandler<ResolveNodeAccessQuery, NodeAccess?>
    {
        public async Task<NodeAccess?> Handle(ResolveNodeAccessQuery request, CancellationToken ct)
        {
            IReadOnlyDictionary<Guid, NodeAccess> accesses = await mediator.Send(
                new ResolveNodesAccessQuery(request.ActorId, [request.NodeId]), ct);
            return accesses.GetValueOrDefault(request.NodeId);
        }
    }
}
