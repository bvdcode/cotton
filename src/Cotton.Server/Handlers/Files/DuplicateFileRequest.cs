// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Server.Extensions;
using Cotton.Server.Services;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;

namespace Cotton.Server.Handlers.Files
{
    public record DuplicateFileRequest(
        NodeFile Source,
        Node Parent,
        string Name,
        Dictionary<string, string?>? Metadata = null) : IRequest<DuplicatedFile>;

    public class DuplicateFileRequestHandler(
        CottonDbContext _dbContext,
        UserStorageQuotaService _quota,
        ISyncChangeRecorder _syncChanges) : IRequestHandler<DuplicateFileRequest, DuplicatedFile>
    {
        public async Task<DuplicatedFile> Handle(DuplicateFileRequest request, CancellationToken ct)
        {
            NodeFile source = request.Source;
            long addedBytes = await _quota.EnsureCanAddFileReferenceAsync(
                request.Parent.OwnerId, source.FileManifestId, ct);
            NodeFile copy = source.CopyTo(request.Parent, request.Name);
            copy.Metadata = NodeMetadataPatch.Apply(copy.Metadata, request.Metadata);
            copy.FileManifest = source.FileManifest;
            source.FileManifest.ResetFailedPreview();
            _dbContext.NodeFiles.Add(copy);
            _syncChanges.StageFileChange(SyncChangeKind.FileCreated, copy, request.Parent.LayoutId);
            await _dbContext.SaveChangesAsync(ct);
            return new DuplicatedFile(copy, addedBytes);
        }
    }
}
