// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Extensions;
using Cotton.Server.Services.FileMetadata;
using Cotton.Server.Services.Streaming;
using Cotton.Storage.Abstractions;
using Cotton.Storage.Extensions;
using Cotton.Storage.Pipelines;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using System.Globalization;

namespace Cotton.Server.Handlers.Files
{
    internal record GetHlsVideoPlanQuery(NodeFile NodeFile) : IRequest<HlsVideoPlan>;

    internal class GetHlsVideoPlanQueryHandler(
        IStoragePipeline storage, HlsPlayback playback)
        : IRequestHandler<GetHlsVideoPlanQuery, HlsVideoPlan>,
          IRequestHandler<GetHlsPlaylistQuery, string>, IRequestHandler<GetHlsSegmentQuery, byte[]>
    {
        public Task<HlsVideoPlan> Handle(GetHlsVideoPlanQuery request, CancellationToken ct) =>
            playback.GetPlanAsync(Source(request.NodeFile.FileManifest), ct);

        public Task<string> Handle(GetHlsPlaylistQuery request, CancellationToken ct) =>
            playback.GetPlaylistAsync(Source(request.NodeFile.FileManifest), request.Rendition, request.SegmentUrl, ct);

        public Task<byte[]> Handle(GetHlsSegmentQuery request, CancellationToken ct) =>
            playback.GetSegmentAsync(Source(request.NodeFile.FileManifest), request.Plan, request.Rendition, request.SegmentIndex, ct);

        private HlsSource Source(FileManifest manifest) =>
            new(manifest.Id, () => OpenSource(manifest), GetDimensions(manifest));

        private static (int Width, int Height)? GetDimensions(FileManifest manifest)
        {
            if (manifest.Metadata is not { } metadata
                || !int.TryParse(metadata.GetValueOrDefault(FileContentMetadataKeys.MediaWidth),
                    NumberStyles.None, CultureInfo.InvariantCulture, out int width)
                || !int.TryParse(metadata.GetValueOrDefault(FileContentMetadataKeys.MediaHeight),
                    NumberStyles.None, CultureInfo.InvariantCulture, out int height))
            {
                return null;
            }
            return (width, height);
        }

        private Stream OpenSource(FileManifest manifest)
        {
            PipelineContext context = new()
            {
                FileSizeBytes = manifest.SizeBytes,
                ChunkLengths = manifest.FileManifestChunks.GetChunkLengths(),
            };

            return storage.GetBlobStream(manifest.FileManifestChunks.GetChunkHashes(), context);
        }
    }
}
