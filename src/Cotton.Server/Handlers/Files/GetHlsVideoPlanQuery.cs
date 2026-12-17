// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Extensions;
using Cotton.Server.Services;
using Cotton.Server.Services.FileMetadata;
using Cotton.Storage.Abstractions;
using Cotton.Storage.Extensions;
using Cotton.Storage.Pipelines;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;

namespace Cotton.Server.Handlers.Files
{
    internal record GetHlsVideoPlanQuery(NodeFile NodeFile) : IRequest<HlsVideoPlan>;

    internal class GetHlsVideoPlanQueryHandler(
        IStoragePipeline storage,
        VideoTranscoder transcoder,
        HlsTranscodeCoordinator coordinator,
        HlsSegmentCache cache)
        : IRequestHandler<GetHlsVideoPlanQuery, HlsVideoPlan>, IRequestHandler<GetHlsSegmentQuery, byte[]>
    {
        public async Task<HlsVideoPlan> Handle(GetHlsVideoPlanQuery request, CancellationToken ct)
        {
            FileManifest manifest = request.NodeFile.FileManifest;
            HlsVideoPlanKey key = new(manifest.Id,
                manifest.Metadata?.GetValueOrDefault(FileContentMetadataKeys.MediaWidth),
                manifest.Metadata?.GetValueOrDefault(FileContentMetadataKeys.MediaHeight));
            if (cache.TryGetPlan(key, out HlsVideoPlan? plan))
            {
                return plan;
            }

            await using IAsyncDisposable manifestLease = await coordinator.EnterManifestAsync(manifest.Id, ct);
            if (cache.TryGetPlan(key, out plan))
            {
                return plan;
            }

            await using IAsyncDisposable probeLease = await coordinator.EnterProbeAsync(ct);
            plan = await WithIndexedInputAsync(manifest, input => transcoder.PlanAsync(input, ct, manifest.Metadata), ct);
            cache.SetPlan(key, plan);
            return plan;
        }

        public async Task<byte[]> Handle(GetHlsSegmentQuery request, CancellationToken ct)
        {
            FileManifest manifest = request.NodeFile.FileManifest;
            string key = HlsSegmentCache.BuildKey(manifest.Id, request.Rendition.Quality, request.SegmentIndex);
            if (cache.TryGet(key, out byte[]? bytes))
            {
                return bytes;
            }

            await using IAsyncDisposable segmentLease = await coordinator.EnterSegmentAsync(key, ct);
            if (cache.TryGet(key, out bytes))
            {
                return bytes;
            }

            await using IAsyncDisposable manifestLease = await coordinator.EnterManifestAsync(manifest.Id, ct);
            await using IAsyncDisposable transcodeLease = await coordinator.EnterTranscodeAsync(ct);
            bytes = await WithIndexedInputAsync(manifest,
                input => transcoder.TranscodeSegmentAsync(input, request.Plan, request.Rendition, request.SegmentIndex, ct), ct);
            cache.Set(key, bytes);
            return bytes;
        }

        private async Task<T> WithIndexedInputAsync<T>(
            FileManifest manifest, Func<HlsIndexedInput, Task<T>> read, CancellationToken ct)
        {
            HlsIndexedInput? input = cache.TakeIndexedInput(manifest.Id);
            try
            {
                if (input is null)
                {
                    input = await transcoder.OpenInputAsync(new HlsByteSource(OpenSource(manifest)), ct,
                        preferCues: manifest.FileManifestChunks.Count > 1);
                }
                else
                {
                    input.Attach(OpenSource(manifest));
                }

                T result = await read(input);
                await input.DetachAsync();
                cache.ReturnIndexedInput(manifest.Id, input);
                input = null;
                return result;
            }
            finally
            {
                if (input is not null)
                {
                    await input.DisposeAsync();
                }
            }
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
