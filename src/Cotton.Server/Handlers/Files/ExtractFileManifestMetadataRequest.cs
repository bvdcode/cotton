// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Files;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Extensions;
using Cotton.Server.Services;
using Cotton.Server.Services.FileMetadata;
using Cotton.Storage.Abstractions;
using Cotton.Storage.Extensions;
using Cotton.Storage.Pipelines;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Mapster;
using Microsoft.EntityFrameworkCore;
using System.Net;

namespace Cotton.Server.Handlers.Files
{
    /// <summary>
    /// Extracts deterministic content metadata for a file manifest.
    /// </summary>
    public class ExtractFileManifestMetadataRequest : IRequest<NodeFileManifestDto?>
    {
        public Guid? NodeFileId { get; set; }

        public Guid? FileManifestId { get; set; }

        public Guid? UserId { get; set; }

        public bool Notify { get; set; }
    }

    /// <summary>
    /// Handles deterministic content metadata extraction.
    /// </summary>
    public class ExtractFileManifestMetadataRequestHandler(
        CottonDbContext _dbContext,
        IStoragePipeline _storage,
        FileContentMetadataExtractorProvider _extractorProvider,
        IEventNotificationService _eventNotification,
        ILogger<ExtractFileManifestMetadataRequestHandler> _logger)
        : IRequestHandler<ExtractFileManifestMetadataRequest, NodeFileManifestDto?>
    {
        public async Task<NodeFileManifestDto?> Handle(
            ExtractFileManifestMetadataRequest request,
            CancellationToken cancellationToken)
        {
            ValidateRequest(request);

            FileManifest? manifest = await LoadManifestAsync(request, cancellationToken);
            if (manifest is null)
            {
                return null;
            }

            if (HasExtractedMetadata(manifest))
            {
                return MapRequestedFile(request, manifest);
            }

            bool visibleMetadataChanged = await ExtractAndStoreAsync(manifest, cancellationToken);
            if (visibleMetadataChanged && request.Notify)
            {
                await NotifyManifestFilesUpdatedAsync(manifest, cancellationToken);
            }

            return MapRequestedFile(request, manifest);
        }

        private static void ValidateRequest(ExtractFileManifestMetadataRequest request)
        {
            if (request.NodeFileId is null && request.FileManifestId is null)
            {
                throw new ArgumentException("Either node file id or file manifest id is required.");
            }
        }

        private async Task<FileManifest?> LoadManifestAsync(
            ExtractFileManifestMetadataRequest request,
            CancellationToken cancellationToken)
        {
            IQueryable<FileManifest> query = _dbContext.FileManifests
                .Include(x => x.NodeFiles)
                .Include(x => x.FileManifestChunks)
                .ThenInclude(x => x.Chunk)
                .AsSplitQuery();

            if (request.NodeFileId is Guid nodeFileId)
            {
                query = query.Where(x => x.NodeFiles.Any(nodeFile =>
                    nodeFile.Id == nodeFileId
                    && (!request.UserId.HasValue || nodeFile.OwnerId == request.UserId.Value)));
            }
            else if (request.FileManifestId is Guid fileManifestId)
            {
                query = query.Where(x => x.Id == fileManifestId);
                if (request.UserId is Guid userId)
                {
                    query = query.Where(x => x.NodeFiles.Any(nodeFile => nodeFile.OwnerId == userId));
                }
            }

            return await query.SingleOrDefaultAsync(cancellationToken);
        }

        private static bool HasExtractedMetadata(FileManifest manifest)
        {
            return FileContentMetadataDictionary.HasCurrentVersion(manifest.Metadata, manifest.NodeFiles.Any(file =>
                file.ContentType.StartsWith("audio/", StringComparison.Ordinal)
                || file.ContentType.StartsWith("video/", StringComparison.Ordinal)));
        }

        private async Task<bool> ExtractAndStoreAsync(FileManifest manifest, CancellationToken cancellationToken)
        {
            IEnumerable<string> contentTypes = manifest.NodeFiles
                .Select(file => file.ContentType)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            string? extractionError = null;
            foreach (string contentType in contentTypes)
            {
                IFileContentMetadataExtractor? extractor = _extractorProvider.GetExtractor(contentType);
                if (extractor is null)
                {
                    continue;
                }

                IReadOnlyDictionary<string, string> extracted;
                try
                {
                    extracted = await ExtractManifestMetadataAsync(manifest, extractor, contentType, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (FileMetadataUnavailableException ex)
                {
                    extractionError = ex.Message;
                    _logger.LogDebug(ex,
                        "Metadata is unavailable for file manifest {FileManifestId} content type {ContentType}.",
                        manifest.Id, contentType);
                    continue;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to extract metadata for file manifest {FileManifestId}", manifest.Id);
                    return false;
                }
                if (extracted.Count == 0)
                {
                    continue;
                }

                Dictionary<string, string>? oldMetadata = manifest.Metadata is null
                    ? null
                    : new Dictionary<string, string>(manifest.Metadata, StringComparer.Ordinal);
                manifest.Metadata = FileContentMetadataDictionary.ReplaceManagedValues(manifest.Metadata, extracted);
                await SaveManifestMetadataAsync(manifest, cancellationToken);
                return !AreEquivalent(oldMetadata, manifest.Metadata);
            }

            return await MarkMetadataProcessedAsync(manifest, extractionError, cancellationToken);
        }

        private async Task<bool> MarkMetadataProcessedAsync(FileManifest manifest, string? error, CancellationToken cancellationToken)
        {
            Dictionary<string, string>? oldMetadata = manifest.Metadata;
            manifest.Metadata = FileContentMetadataDictionary.MarkProcessed(manifest.Metadata, error);
            await SaveManifestMetadataAsync(manifest, cancellationToken);
            return !AreEquivalent(oldMetadata, manifest.Metadata);
        }

        internal async Task SaveManifestMetadataAsync(
            FileManifest manifest,
            CancellationToken cancellationToken)
        {
            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                _logger.LogInformation(
                    ex,
                    "Rejected stale metadata update for file manifest {FileManifestId}",
                    manifest.Id);
                throw new WebApiException(
                    HttpStatusCode.Conflict,
                    nameof(FileManifest),
                    "The file manifest changed while metadata was being extracted. Retry the operation.");
            }
        }

        private async Task<IReadOnlyDictionary<string, string>> ExtractManifestMetadataAsync(
            FileManifest manifest,
            IFileContentMetadataExtractor extractor,
            string contentType,
            CancellationToken cancellationToken)
        {
            string[] uids = manifest.FileManifestChunks.GetChunkHashes();
            PipelineContext pipelineContext = new()
            {
                FileSizeBytes = manifest.SizeBytes,
                ChunkLengths = manifest.FileManifestChunks.GetChunkLengths(),
            };

            await using Stream stream = _storage.GetBlobStream(uids, pipelineContext);
            return await extractor.ExtractAsync(stream, contentType, cancellationToken);
        }

        private async Task NotifyManifestFilesUpdatedAsync(FileManifest manifest, CancellationToken cancellationToken)
        {
            foreach (NodeFile nodeFile in manifest.NodeFiles)
            {
                await _eventNotification.NotifyFileUpdatedAsync(nodeFile.Id, cancellationToken);
            }
        }

        private static NodeFileManifestDto? MapRequestedFile(
            ExtractFileManifestMetadataRequest request,
            FileManifest manifest)
        {
            NodeFile? nodeFile = request.NodeFileId is Guid nodeFileId
                ? manifest.NodeFiles.SingleOrDefault(x => x.Id == nodeFileId)
                : null;

            return nodeFile?.Adapt<NodeFileManifestDto>();
        }

        private static bool AreEquivalent(
            IReadOnlyDictionary<string, string>? left,
            IReadOnlyDictionary<string, string>? right)
        {
            if ((left?.Count ?? 0) != (right?.Count ?? 0))
            {
                return false;
            }

            if (left is null || right is null)
            {
                return true;
            }

            foreach ((string key, string value) in left)
            {
                if (!right.TryGetValue(key, out string? rightValue) || rightValue != value)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
