// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Files;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Models.Enums;
using Cotton.Server.Abstractions;
using Cotton.Server.Extensions;
using Cotton.Server.Jobs;
using Cotton.Server.Handlers.Layouts;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Models;
using Cotton.Server.Models.Dto;
using Cotton.Server.Notifications;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using Cotton.Storage.Abstractions;
using Cotton.Storage.Extensions;
using Cotton.Storage.Pipelines;
using Cotton.Topology.Abstractions;
using Cotton.Validators;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using EasyExtensions.Quartz.Extensions;
using Mapster;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Quartz;

namespace Cotton.Server.Handlers.Files
{
    public class CreateFileRequest : IRequest<NodeFileManifestDto>
    {
        public Guid NodeId { get; set; }

        public string[] ChunkHashes { get; set; } = [];

        public string Name { get; set; } = null!;

        public string ContentType { get; set; } = null!;

        public string Hash { get; set; } = null!;

        public Dictionary<string, string>? Metadata { get; set; }

        public bool Validate { get; set; }

        public Guid UserId { get; set; }

        public bool ForceDisableDeduplication { get; set; }

        public string? PublicShareToken { get; set; }
    }

    public class CreateFileRequestHandler(
        CottonDbContext _dbContext,
        IStoragePipeline _storage,
        ILogger<CreateFileRequestHandler> _logger,
        ILayoutService _layouts,
        SettingsProvider _settingsProvider,
        FileManifestService _fileManifestService,
        ISyncChangeRecorder _syncChanges,
        UserStorageQuotaService _quota,
        ILayoutMutationGate _layoutGate,
        ISchedulerFactory _scheduler,
        IEventNotificationService _notifications,
        CommittedMutationEffects _effects,
        IMediator _mediator) : IRequestHandler<CreateFileRequest, NodeFileManifestDto>
    {
        public async Task<NodeFileManifestDto> Handle(CreateFileRequest request, CancellationToken cancellationToken)
        {
            NodeAccess parentAccess = await _mediator.Send(
                new RequireNodeAccessQuery(request.UserId, request.NodeId, NodeAccessRight.Content),
                cancellationToken);
            Layout layout = await _layouts.GetOrCreateLatestUserLayoutAsync(parentAccess.OwnerId, cancellationToken);

            // Resolve once before expensive manifest/hash work so invalid targets fail fast.
            // The target is re-read inside the transaction before the namespace write.
            Node preTransactionNode = await GetTargetNodeAsync(
                request,
                layout.Id,
                parentAccess.OwnerId,
                tracking: false,
                cancellationToken);
            string nameKey = ValidateNameAndGetKey(request.Name);

            List<Chunk> chunks = await _fileManifestService.GetChunksAsync(request.ChunkHashes, request.UserId, cancellationToken, request.ForceDisableDeduplication);
            byte[] proposedHash = Hasher.FromHexStringHash(request.Hash);
            if (request.ForceDisableDeduplication)
            {
                await ValidateUploadedChunksAsync(chunks, proposedHash, cancellationToken);
            }
            FileManifest fileManifest = await GetOrCreateFileManifestAsync(chunks, request, proposedHash, cancellationToken);

            await ValidateContentHashIfRequestedAsync(request, fileManifest, proposedHash, cancellationToken);
            NodeFile nodeFile;
            string fileName = request.Name;
            Guid? shareId = null;
            long addedBytes;
            await using (IAsyncDisposable layoutGate = await _layoutGate.EnterAsync(
                preTransactionNode.LayoutId,
                cancellationToken))
            await using (IAsyncDisposable quotaGate = await _quota.EnterMutationAsync(
                parentAccess.OwnerId,
                cancellationToken))
            await using (IDbContextTransaction tx = await _dbContext.Database.BeginTransactionAsync(
                cancellationToken))
            {
                parentAccess = await _mediator.Send(
                    new RequireNodeAccessQuery(request.UserId, request.NodeId, NodeAccessRight.Content),
                    cancellationToken);
                if (request.PublicShareToken is not null)
                {
                    SharedNodeAccess access = await _mediator.Send(
                        new RequireSharedUploadAccessQuery(request.PublicShareToken, request.NodeId), cancellationToken);
                    shareId = access.ShareId;
                    if (access.HideFolderContent)
                    {
                        fileName = await _mediator.Send(
                            new FindSharedUploadNameQuery(request.NodeId, request.UserId, request.Name), cancellationToken);
                        nameKey = ValidateNameAndGetKey(fileName);
                    }
                }
                Node node = await GetTargetNodeAsync(
                    request,
                    preTransactionNode.LayoutId,
                    parentAccess.OwnerId,
                    tracking: true,
                    cancellationToken);
                await EnsureNoDuplicatesAsync(
                    node.Id,
                    parentAccess.OwnerId,
                    nameKey,
                    cancellationToken);
                addedBytes = await _quota.EnsureCanAddFileReferenceAsync(
                    parentAccess.OwnerId,
                    fileManifest.Id,
                    cancellationToken);

                nodeFile = await CreateNodeFileAsync(
                    node,
                    fileManifest,
                    request,
                    parentAccess.OwnerId,
                    fileName,
                    cancellationToken);
                await tx.CommitAsync(cancellationToken);
            }

            _quota.RecordLogicalBytesAdded(parentAccess.OwnerId, addedBytes);

            NodeFileManifestDto file = nodeFile.Adapt<NodeFileManifestDto>();
            await _effects.RunAsync(nameof(ComputeManifestHashesJob), () => _scheduler.TriggerJobAsync<ComputeManifestHashesJob>());
            await _effects.RunAsync(nameof(GeneratePreviewJob), () => _scheduler.TriggerJobAsync<GeneratePreviewJob>());
            await _effects.RunAsync(nameof(GenerateFileEmbeddingsJob), () => _scheduler.TriggerJobAsync<GenerateFileEmbeddingsJob>());
            await _effects.RunAsync(nameof(ExtractFileMetadataJob), () => _scheduler.TriggerJobAsync<ExtractFileMetadataJob>());
            await _effects.RunAsync(nameof(IEventNotificationService.NotifyFileCreatedAsync),
                () => _notifications.NotifyFileCreatedAsync(file, CancellationToken.None));
            await _effects.RunAsync(nameof(FileUploadedNotification), () => _mediator.Publish(
                new FileUploadedNotification(parentAccess.OwnerId, nodeFile.NodeId, nodeFile.Id, shareId), CancellationToken.None));
            return file;
        }

        private async Task ValidateUploadedChunksAsync(List<Chunk> chunks, byte[] proposedHash, CancellationToken ct)
        {
            PipelineContext context = new() { FileSizeBytes = chunks.Sum(chunk => chunk.PlainSizeBytes) };
            string[] hashes = [.. chunks.Select(chunk => Hasher.ToHexStringHash(chunk.Hash))];
            await using Stream stream = _storage.GetBlobStream(hashes, context);
            byte[] actualHash = await Hasher.HashDataAsync(stream, ct);
            if (!actualHash.SequenceEqual(proposedHash))
            {
                throw new BadRequestException("File content hash does not match the uploaded chunks.");
            }
        }

        private async Task<Node> GetTargetNodeAsync(
            CreateFileRequest request,
            Guid layoutId,
            Guid ownerId,
            bool tracking,
            CancellationToken ct)
        {
            IQueryable<Node> query = _dbContext.Nodes
                .Where(x => x.Id == request.NodeId
                    && x.Type == NodeType.Default
                    && x.OwnerId == ownerId
                    && x.LayoutId == layoutId);

            if (!tracking)
            {
                query = query.AsNoTracking();
            }

            Node? node = await query.SingleOrDefaultAsync(cancellationToken: ct);

            return node ?? throw new EntityNotFoundException<Node>();
        }

        private static string ValidateNameAndGetKey(string name)
        {
            bool isValidName = NameValidator.TryNormalizeAndValidate(name, out _, out string errorMessage);
            if (!isValidName)
            {
                throw new BadRequestException($"Invalid file name: {errorMessage}");
            }

            return NameValidator.NormalizeAndGetNameKey(name);
        }

        private async Task EnsureNoDuplicatesAsync(Guid nodeId, Guid userId, string nameKey, CancellationToken ct)
        {
            bool fileExists = await _dbContext.NodeFiles
                .AnyAsync(x => x.NodeId == nodeId
                    && x.OwnerId == userId
                    && x.NameKey == nameKey,
                    cancellationToken: ct);
            if (fileExists)
            {
                throw new DuplicateException(nameKey);
            }

            bool nodeExists = await _dbContext.Nodes
                .AnyAsync(x => x.ParentId == nodeId
                    && x.OwnerId == userId
                    && x.NameKey == nameKey
                    && x.Type == NodeType.Default,
                    ct);
            if (nodeExists)
            {
                throw new DuplicateException(nameKey);
            }
        }

        private async Task<FileManifest> GetOrCreateFileManifestAsync(
            List<Chunk> chunks,
            CreateFileRequest request,
            byte[] proposedHash,
            CancellationToken ct)
        {
            FileManifest? fileManifest = await _fileManifestService.GetReusableOwnedManifestAsync(
                proposedHash,
                request.UserId,
                includeChunks: request.Validate,
                ct);
            if (fileManifest is not null)
            {
                await _fileManifestService.ClearGcSchedulesForManifestReferencesAsync(fileManifest.Id, ct);

                ServerSettingsSnapshot settings = _settingsProvider.GetServerSettings();
                if (!settings.AllowCrossUserDeduplication
                    && (fileManifest.SmallFilePreviewHash is not null
                        || fileManifest.SmallFilePreviewHashEncrypted is not null
                        || fileManifest.PreviewGenerationError is not null))
                {
                    fileManifest.SmallFilePreviewHash = null;
                    fileManifest.SmallFilePreviewHashEncrypted = null;
                    fileManifest.PreviewGenerationError = null;
                    await _dbContext.SaveChangesAsync(ct);
                }
                return fileManifest;
            }

            return await _fileManifestService.CreateNewFileManifestAsync(
                chunks,
                proposedHash,
                request.UserId,
                request.Validate,
                ct,
                computedContentHash: request.ForceDisableDeduplication ? proposedHash : null);
        }

        private async Task ValidateContentHashIfRequestedAsync(
            CreateFileRequest request,
            FileManifest fileManifest,
            byte[] proposedHash,
            CancellationToken ct)
        {
            if (!request.Validate || fileManifest.ComputedContentHash is not null)
            {
                return;
            }

            string[] hashes = fileManifest.FileManifestChunks.GetChunkHashes();
            PipelineContext pipelineContext = new()
            {
                FileSizeBytes = fileManifest.SizeBytes
            };

            await using Stream stream = _storage.GetBlobStream(hashes, pipelineContext);
            byte[] computedContentHash = await Hasher.HashDataAsync(stream, ct);
            if (!computedContentHash.SequenceEqual(proposedHash))
            {
                _logger.LogWarning(
                    "File content hash mismatch for user {UserId}, file {FileName}.",
                    request.UserId,
                    request.Name);
                throw new BadRequestException("File content hash does not match the provided hash.");
            }

            fileManifest.ComputedContentHash = computedContentHash;
            await _dbContext.SaveChangesAsync(ct);
        }

        private async Task<NodeFile> CreateNodeFileAsync(
            Node node,
            FileManifest fileManifest,
            CreateFileRequest request,
            Guid ownerId,
            string fileName,
            CancellationToken ct)
        {
            NodeFile newNodeFile = new()
            {
                Node = node,
                NodeId = node.Id,
                OwnerId = ownerId,
                FileManifest = fileManifest,
                FileManifestId = fileManifest.Id,
                Metadata = CopyMetadata(request.Metadata),
            };
            newNodeFile.SetName(fileName);
            fileManifest.ResetFailedPreview();

            await _dbContext.NodeFiles.AddAsync(newNodeFile, ct);
            await _dbContext.SaveChangesAsync(ct);
            newNodeFile.OriginalNodeFileId = newNodeFile.Id;

            _syncChanges.StageFileChange(SyncChangeKind.FileCreated, newNodeFile, node.LayoutId);
            await _dbContext.SaveChangesAsync(ct);
            return newNodeFile;
        }

        private static Dictionary<string, string> CopyMetadata(Dictionary<string, string>? metadata)
        {
            return metadata is { Count: > 0 }
                ? new Dictionary<string, string>(metadata)
                : [];
        }
    }
}
