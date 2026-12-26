// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Server.Models.Requests;
using Cotton.Server.Services;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;

namespace Cotton.Server.Handlers.Files
{
    public record MergeDuplicateFilesRequest(Guid UserId, MergeDuplicateFilesRequestDto Batch) : IRequest<int>;

    public class MergeDuplicateFilesRequestHandler(
        CottonDbContext db,
        ILayoutMutationGate layoutGate,
        UserStorageQuotaService quota,
        ISyncChangeRecorder syncChanges,
        IEventNotificationService notifications,
        CommittedMutationEffects effects) : IRequestHandler<MergeDuplicateFilesRequest, int>
    {
        public async Task<int> Handle(MergeDuplicateFilesRequest request, CancellationToken ct)
        {
            MergeDuplicateFilesRequestDto batch = request.Batch;
            if (batch.SourceParentId == batch.TargetParentId || batch.Files.Any(pair => pair is null)
                || batch.Files.DistinctBy(pair => pair.SourceId).Count() != batch.Files.Length)
            {
                throw new BadRequestException<NodeFile>("Merging requires distinct folders and source files.");
            }

            Guid layoutId = await db.Nodes.AsNoTracking()
                .Where(node => node.Id == batch.SourceParentId && node.OwnerId == request.UserId
                    && node.Type == NodeType.Default && node.Layout.IsActive)
                .Select(node => (Guid?)node.LayoutId).SingleOrDefaultAsync(ct)
                ?? throw new EntityNotFoundException<Node>("Source folder not found.");

            List<NodeFile> duplicates;
            await using (IAsyncDisposable gate = await layoutGate.EnterAsync(layoutId, ct))
            await using (IAsyncDisposable quotaGate = await quota.EnterMutationAsync(request.UserId, ct))
            await using (IDbContextTransaction tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct))
            {
                duplicates = await FindLeadingDuplicatesAsync(request, layoutId, ct);
                if (!batch.RemoveSource || duplicates.Count == 0)
                {
                    return duplicates.Count;
                }
                foreach (NodeFile source in duplicates)
                {
                    syncChanges.StageFileChange(SyncChangeKind.FileDeleted, source, layoutId);
                }
                db.NodeFiles.RemoveRange(duplicates);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                quota.RecordLogicalBytesRemoved(request.UserId, duplicates.Sum(file => file.FileManifest.SizeBytes));
            }

            foreach (NodeFile source in duplicates)
            {
                await effects.RunAsync(nameof(IEventNotificationService.NotifyFileDeletedAsync),
                    () => notifications.NotifyFileDeletedAsync(request.UserId, source.Id, source.NodeId, CancellationToken.None));
            }
            return duplicates.Count;
        }

        private async Task<List<NodeFile>> FindLeadingDuplicatesAsync(
            MergeDuplicateFilesRequest request, Guid layoutId, CancellationToken ct)
        {
            MergeDuplicateFilesRequestDto batch = request.Batch;
            Guid[] sourceIds = [.. batch.Files.Select(pair => pair.SourceId)];
            Guid[] targetIds = [.. batch.Files.Select(pair => pair.TargetId)];
            Dictionary<Guid, NodeFile> files = await db.NodeFiles.Include(file => file.FileManifest)
                .Where(file => file.OwnerId == request.UserId && file.Node.LayoutId == layoutId
                    && file.Node.Type == NodeType.Default
                    && ((file.NodeId == batch.SourceParentId && sourceIds.Contains(file.Id))
                        || (file.NodeId == batch.TargetParentId && targetIds.Contains(file.Id))))
                .ToDictionaryAsync(file => file.Id, ct);
            HashSet<Guid> protectedIds = [];
            if (batch.RemoveSource)
            {
                protectedIds = await db.NodeFiles
                    .Where(file => sourceIds.Contains(file.OriginalNodeFileId) && file.Id != file.OriginalNodeFileId)
                    .Select(file => file.OriginalNodeFileId)
                    .Union(db.DownloadTokens.Where(token => sourceIds.Contains(token.NodeFileId)).Select(token => token.NodeFileId))
                    .ToHashSetAsync(ct);
            }

            List<NodeFile> duplicates = [];
            foreach (MergeDuplicateFileDto pair in batch.Files)
            {
                if (!files.TryGetValue(pair.SourceId, out NodeFile? source) || source.NodeId != batch.SourceParentId
                    || !files.TryGetValue(pair.TargetId, out NodeFile? target) || target.NodeId != batch.TargetParentId
                    || source.FileManifestId != pair.FileManifestId || target.FileManifestId != pair.FileManifestId
                    || source.NameKey != target.NameKey || FileVersionService.IsHistoricalVersion(source)
                    || FileVersionService.IsHistoricalVersion(target) || protectedIds.Contains(source.Id)
                    || !SameMetadata(source.Metadata, target.Metadata))
                {
                    break;
                }
                duplicates.Add(source);
            }
            return duplicates;
        }

        private static bool SameMetadata(Dictionary<string, string>? source, Dictionary<string, string>? target)
            => (source?.Count ?? 0) == (target?.Count ?? 0)
                && (source is null || source.All(pair => target is not null
                    && target.TryGetValue(pair.Key, out string? value) && pair.Value == value));
    }
}
