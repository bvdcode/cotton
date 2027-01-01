// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models.Enums;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Models;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Archives
{
    public record ResolveArchiveResourceOwnersQuery(
        Guid ActorId,
        IReadOnlyCollection<Guid> FileIds,
        IReadOnlyCollection<Guid> NodeIds) : IRequest<Guid[]>;

    public class ResolveArchiveResourceOwnersQueryHandler(
        CottonDbContext dbContext,
        IMediator mediator)
        : IRequestHandler<ResolveArchiveResourceOwnersQuery, Guid[]>
    {
        public async Task<Guid[]> Handle(
            ResolveArchiveResourceOwnersQuery request,
            CancellationToken ct)
        {
            List<ArchiveFileSelection> files = await dbContext.NodeFiles
                .AsNoTracking()
                .Where(file => request.FileIds.Contains(file.Id))
                .Select(file => new ArchiveFileSelection(
                    file.Id,
                    file.OwnerId,
                    file.NodeId,
                    file.Node.OwnerId,
                    file.Node.Type))
                .ToListAsync(ct);
            if (files.Count != request.FileIds.Count
                || files.Any(file => file.NodeType != NodeType.Default
                    || file.OwnerId != file.FolderOwnerId))
            {
                return [];
            }

            List<ArchiveFolderSelection> folders = await dbContext.Nodes
                .AsNoTracking()
                .Where(node => request.NodeIds.Contains(node.Id))
                .Select(node => new ArchiveFolderSelection(node.Id, node.OwnerId, node.Type))
                .ToListAsync(ct);
            if (folders.Count != request.NodeIds.Count
                || folders.Any(folder => folder.NodeType != NodeType.Default))
            {
                return [];
            }

            Guid[] ownerIds = [..
                files.Select(file => file.OwnerId)
                    .Concat(folders.Select(folder => folder.OwnerId))
                    .Distinct()];
            HashSet<Guid> foldersToResolve = [..
                folders.Where(folder => folder.OwnerId != request.ActorId)
                    .Select(folder => folder.Id)
                    .Concat(files.Where(file => file.OwnerId != request.ActorId)
                        .Select(file => file.FolderId))];

            if (foldersToResolve.Count > 0)
            {
                IReadOnlyDictionary<Guid, NodeAccess> accesses = await mediator.Send(
                    new ResolveNodesAccessQuery(request.ActorId, foldersToResolve), ct);
                if (accesses.Count != foldersToResolve.Count
                    || accesses.Values.Any(access => !ownerIds.Contains(access.OwnerId)))
                {
                    return [];
                }
            }

            return ownerIds;
        }

        private record ArchiveFileSelection(
            Guid Id,
            Guid OwnerId,
            Guid FolderId,
            Guid FolderOwnerId,
            NodeType NodeType);

        private record ArchiveFolderSelection(
            Guid Id,
            Guid OwnerId,
            NodeType NodeType);
    }
}
