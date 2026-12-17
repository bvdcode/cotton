// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Microsoft.Extensions.Logging;

namespace Cotton.Streaming
{
    public class HlsPlayback(int maxConcurrentTranscodes, int maxConcurrentProbes,
        HlsSegmentCacheOptions cacheOptions, ILoggerFactory loggerFactory) : IDisposable
    {
        public const string PlaylistContentType = HlsManifestBuilder.ContentType;
        public const string SegmentContentType = "video/mp2t";

        private readonly HlsTranscodeCoordinator _coordinator = new(maxConcurrentTranscodes, maxConcurrentProbes);
        private readonly VideoTranscoder _transcoder = new(loggerFactory.CreateLogger<VideoTranscoder>());
        private readonly HlsSegmentCache _cache = new(cacheOptions, loggerFactory.CreateLogger<HlsSegmentCache>());

        public static bool IsUnsupportedMedia(Exception exception) =>
            exception is InvalidDataException or NotSupportedException or MediaMemoryLimitException;

        public async Task<HlsVideoPlan> GetPlanAsync(HlsSource source, CancellationToken ct)
        {
            HlsVideoPlanKey key = new(source.InputKey, source.Dimensions);
            if (_cache.TryGetPlan(key, out HlsVideoPlan? plan))
            {
                return plan;
            }

            await using IAsyncDisposable manifestLease = await _coordinator.EnterManifestAsync(source.Id, ct);
            if (_cache.TryGetPlan(key, out plan))
            {
                return plan;
            }

            await using IAsyncDisposable probeLease = await _coordinator.EnterProbeAsync(ct);
            plan = await WithIndexedInputAsync(source, input => _transcoder.PlanAsync(input, ct, source.Dimensions), ct);
            _cache.SetPlan(key, plan);
            return plan;
        }

        public async Task<byte[]> GetSegmentAsync(HlsSource source, HlsVideoPlan plan,
            HlsRenditionPlan rendition, int segmentIndex, CancellationToken ct)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(segmentIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(segmentIndex, rendition.SegmentCount);
            HlsSegmentKey key = new(source.InputKey, rendition.Quality, segmentIndex);
            if (_cache.TryGet(key, out byte[]? bytes))
            {
                return bytes;
            }

            await using IAsyncDisposable segmentLease = await _coordinator.EnterSegmentAsync(key, ct);
            if (_cache.TryGet(key, out bytes))
            {
                return bytes;
            }

            await using IAsyncDisposable manifestLease = await _coordinator.EnterManifestAsync(source.Id, ct);
            await using IAsyncDisposable transcodeLease = await _coordinator.EnterTranscodeAsync(ct);
            bytes = await WithIndexedInputAsync(source,
                input => _transcoder.TranscodeSegmentAsync(input, plan, rendition, segmentIndex, ct), ct);
            _cache.Set(key, bytes);
            return bytes;
        }

        private async Task<T> WithIndexedInputAsync<T>(
            HlsSource source, Func<HlsIndexedInput, Task<T>> read, CancellationToken ct)
        {
            HlsIndexedInput? input = _cache.TakeIndexedInput(source.InputKey);
            try
            {
                if (input is null)
                {
                    input = await _transcoder.OpenInputAsync(new HlsByteSource(source.OpenRead()), ct,
                        preferCues: source.PreferCues);
                }
                else
                {
                    input.Attach(source.OpenRead());
                }

                T result = await read(input);
                await input.DetachAsync();
                _cache.ReturnIndexedInput(source.InputKey, input);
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

        public void Dispose()
        {
            _cache.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
