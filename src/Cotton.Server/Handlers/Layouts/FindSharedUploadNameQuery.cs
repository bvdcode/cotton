// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Server.Helpers;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;

namespace Cotton.Server.Handlers.Layouts
{
    public record FindSharedUploadNameQuery(Guid NodeId, Guid OwnerId, string Name) : IRequest<string>;

    public class FindSharedUploadNameQueryHandler(CottonDbContext db)
        : IRequestHandler<FindSharedUploadNameQuery, string>
    {
        public async Task<string> Handle(FindSharedUploadNameQuery request, CancellationToken ct)
        {
            HashSet<string> occupiedKeys = await FolderNames.ReadOccupiedKeysAsync(
                db, request.NodeId, request.OwnerId, ct);
            return FolderNames.FindFree(request.Name, occupiedKeys);
        }
    }
}
