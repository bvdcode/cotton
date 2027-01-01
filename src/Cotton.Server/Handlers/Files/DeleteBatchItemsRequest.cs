// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Files;
using Cotton.Server.Abstractions;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Models;
using Cotton.Server.Services;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cotton.Server.Handlers.Files
{
    public record DeleteBatchItemsRequest(Guid UserId, IReadOnlyList<BatchItemRequestDto> Items, bool SkipTrash, FileDeletionCondition? Condition = null)
        : IRequest<IReadOnlyList<BatchItemResultDto>>;

    public class DeleteBatchItemsRequestHandler(
        CottonDbContext _db, IMediator _mediator, ILayoutMutationGate _layoutGate,
        UserStorageQuotaService _quota, IEventNotificationService _notifications,
        CommittedMutationEffects _effects, ILogger<DeleteBatchItemsRequestHandler> _logger)
        : IRequestHandler<DeleteBatchItemsRequest, IReadOnlyList<BatchItemResultDto>>
    {
        public async Task<IReadOnlyList<BatchItemResultDto>> Handle(DeleteBatchItemsRequest request, CancellationToken ct)
        {
            BatchItemRequestDto[] items = [.. (await GroupByOwnerAsync(request, ct)).SelectMany(group => group)];
            Guid[] folderIds = SelectIds(items, BatchItemKind.Folder);
            Guid[] fileIds = SelectIds(items, BatchItemKind.File);
            Guid[] layoutIds = await _db.Nodes.AsNoTracking()
                .Where(x => folderIds.Contains(x.Id)).Select(x => x.LayoutId)
                .Union(_db.NodeFiles.Where(x => fileIds.Contains(x.Id)).Select(x => x.Node.LayoutId))
                .Distinct().OrderBy(x => x).ToArrayAsync(ct);
            List<IAsyncDisposable> leases = [];
            try
            {
                foreach (Guid layoutId in layoutIds)
                {
                    leases.Add(await _layoutGate.EnterAsync(layoutId, ct));
                }
                return await DeleteAsync(request, ct);
            }
            finally
            {
                for (int index = leases.Count - 1; index >= 0; index--)
                {
                    await leases[index].DisposeAsync();
                }
            }
        }

        private async Task<IReadOnlyList<BatchItemResultDto>> DeleteAsync(DeleteBatchItemsRequest request, CancellationToken ct)
        {
            await using IDbContextTransaction tx = await _db.Database.BeginTransactionAsync(ct);
            HashSet<Guid> deletedFolderIds = [];
            HashSet<Guid> deletedFileIds = [];
            Dictionary<Guid, long> removedBytesByOwner = [];
            Dictionary<Guid, Guid[]> changedFoldersByOwner = [];
            IReadOnlyDictionary<Guid, Guid[]> mountParents = await _mediator.Send(
                new ResolveMountParentsQuery(SelectIds(request.Items, BatchItemKind.Folder)), ct);
            foreach (IGrouping<Guid, BatchItemRequestDto> items in await GroupByOwnerAsync(request, ct))
            {
                DeletionBatch batch = await _mediator.Send(
                    new LoadDeletionBatchQuery(items.Key, [.. items], request.SkipTrash, request.Condition), ct);
                deletedFolderIds.UnionWith(batch.SelectedFolderIds);
                deletedFileIds.UnionWith(batch.SelectedFileIds);
                if (batch.Folders.Count + batch.Files.Count == 0)
                {
                    continue;
                }

                changedFoldersByOwner[items.Key] = [.. batch.Folders.Select(folder => folder.ParentId!.Value)
                    .Concat(batch.Files.Select(file => file.NodeId))
                    .Distinct()];
                if (request.SkipTrash)
                {
                    removedBytesByOwner[items.Key] = await _mediator.Send(
                        new PermanentlyDeleteBatchRequest(items.Key, batch), ct);
                }
                else
                {
                    await _mediator.Send(new MoveDeletionBatchToTrashRequest(items.Key, batch), ct);
                }
            }

            await tx.CommitAsync(ct);
            foreach ((Guid ownerId, long removedBytes) in removedBytesByOwner)
            {
                _quota.RecordLogicalBytesRemoved(ownerId, removedBytes);
            }

            foreach ((Guid ownerId, Guid[] folderIds) in changedFoldersByOwner)
            {
                await _effects.RunAsync(nameof(IEventNotificationService.NotifyFolderContentsChangedAsync),
                    () => _notifications.NotifyFolderContentsChangedAsync(ownerId, folderIds, CancellationToken.None));
            }
            await _effects.RunAsync(nameof(MountParentNotificationExtensions.NotifyMountParentsChangedAsync),
                () => _notifications.NotifyMountParentsChangedAsync(mountParents));

            _logger.LogInformation("User {UserId} deleted {Folders} folders and {Files} files; permanent: {Permanent}.",
                request.UserId, deletedFolderIds.Count, deletedFileIds.Count, request.SkipTrash);
            return request.Items.Select(item =>
            {
                bool deleted = item.Kind switch
                {
                    BatchItemKind.Folder => deletedFolderIds.Contains(item.Id),
                    BatchItemKind.File => deletedFileIds.Contains(item.Id),
                    _ => false,
                };
                return new BatchItemResultDto { Id = item.Id, Kind = item.Kind, Deleted = deleted, Failed = !deleted };
            }).ToList();
        }

        private async Task<IReadOnlyList<IGrouping<Guid, BatchItemRequestDto>>> GroupByOwnerAsync(
            DeleteBatchItemsRequest request,
            CancellationToken ct)
        {
            Guid[] folderIds = SelectIds(request.Items, BatchItemKind.Folder);
            Guid[] fileIds = SelectIds(request.Items, BatchItemKind.File);
            Dictionary<Guid, Guid> fileFolders = await _db.NodeFiles.AsNoTracking()
                .Where(file => fileIds.Contains(file.Id) && file.OwnerId == file.Node.OwnerId)
                .ToDictionaryAsync(file => file.Id, file => file.NodeId, ct);
            IReadOnlyDictionary<Guid, NodeAccess> accesses = await _mediator.Send(
                new ResolveNodesAccessQuery(request.UserId, [.. folderIds.Union(fileFolders.Values)]), ct);

            List<(Guid OwnerId, BatchItemRequestDto Item)> allowed = [];
            foreach (BatchItemRequestDto item in request.Items)
            {
                bool isFile = item.Kind == BatchItemKind.File;
                Guid folderId = isFile ? fileFolders.GetValueOrDefault(item.Id) : item.Id;
                if (!accesses.TryGetValue(folderId, out NodeAccess? access))
                {
                    continue;
                }

                bool canDelete = isFile ? access.CanChangeContent : access.CanChangeItem;
                if (!canDelete || (request.SkipTrash && !access.IsOwner))
                {
                    throw new AccessDeniedException("The requested deletion is not permitted.");
                }
                allowed.Add((access.OwnerId, item));
            }

            return [.. allowed.GroupBy(entry => entry.OwnerId, entry => entry.Item)];
        }

        private static Guid[] SelectIds(IEnumerable<BatchItemRequestDto> items, BatchItemKind kind)
            => [.. items.Where(item => item.Kind == kind).Select(item => item.Id).Distinct()];
    }
}
