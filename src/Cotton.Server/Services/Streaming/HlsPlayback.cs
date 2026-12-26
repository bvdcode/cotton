// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Cotton.Server.Services.Streaming
{
    internal class HlsPlayback(int maxConcurrentTranscodes, int maxConcurrentProbes,
        HlsSegmentCacheOptions cacheOptions, ILoggerFactory loggerFactory) : IDisposable
    {
        private static readonly TimeSpan PlanPreparationTimeout = TimeSpan.FromSeconds(60);

        public const string PlaylistContentType = "application/vnd.apple.mpegurl";
        public const string SegmentContentType = "video/mp2t";

        private readonly HlsTranscodeCoordinator _coordinator = new(maxConcurrentTranscodes, maxConcurrentProbes);
        private readonly HlsSegmentCache _cache = new(cacheOptions, loggerFactory.CreateLogger<HlsSegmentCache>());

        public static bool IsUnsupportedMedia(Exception exception) =>
            MediaReadErrors.Classify(exception) is MediaReadErrorKind.InvalidData or MediaReadErrorKind.Unsupported
            || exception is MediaMemoryLimitException;

        public async Task<HlsVideoPlan> GetPlanAsync(HlsSource source, CancellationToken ct)
        {
            HlsVideoPlanKey key = new(source.Id, source.Dimensions);
            if (_cache.TryGetPlan(key, out HlsVideoPlan? plan))
            {
                return plan;
            }

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(PlanPreparationTimeout);
            try
            {
                await using IAsyncDisposable manifestLease = await _coordinator.EnterManifestAsync(source.Id, timeout.Token);
                if (_cache.TryGetPlan(key, out plan))
                {
                    return plan;
                }

                await using IAsyncDisposable probeLease = await _coordinator.EnterProbeAsync(timeout.Token);
                plan = await WithSessionAsync(source, HlsRenditionProfile.Automatic, requiresInput: false,
                    session => ValueTask.FromResult(new HlsVideoPlan(session.Plan, source.Dimensions, timeout.Token)), timeout.Token);
                _cache.SetPlan(key, plan);
                return plan;
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested && timeout.IsCancellationRequested)
            {
                throw new TimeoutException("HLS video planning timed out.", ex);
            }
        }

        public async Task<byte[]> GetSegmentAsync(HlsSource source, HlsVideoPlan plan,
            HlsRenditionPlan rendition, int segmentIndex, CancellationToken ct)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(segmentIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(segmentIndex, plan.SegmentCount);
            HlsSegmentKey key = new(source.Id, rendition.Rendition, segmentIndex);
            if (_cache.TryGet(key, out byte[]? bytes))
            {
                return bytes;
            }

            await using IAsyncDisposable manifestLease = await _coordinator.EnterManifestAsync(source.Id, ct);
            if (_cache.TryGet(key, out bytes))
            {
                return bytes;
            }

            await using IAsyncDisposable transcodeLease = await _coordinator.EnterTranscodeAsync(ct);
            bytes = await WithSessionAsync(source, rendition.Options, requiresInput: true, async session =>
            {
                using MemoryStream output = new();
                await session.WriteSegmentAsync(segmentIndex, output, ct);
                return output.ToArray();
            }, ct);
            _cache.Set(key, bytes);
            return bytes;
        }

        private async ValueTask<T> WithSessionAsync<T>(HlsSource source, MediaHlsOptions options,
            bool requiresInput, Func<MediaHlsSession, ValueTask<T>> read, CancellationToken ct)
        {
            MediaHlsSession? session = _cache.TakeSession((source.Id, options));
            try
            {
                await using Stream? stream = session is null || requiresInput ? source.OpenRead() : null;
                if (stream is { CanSeek: false })
                {
                    throw new NotSupportedException("HLS requires seekable storage.");
                }

                if (session is null)
                {
                    session = await MediaFile.OpenHlsAsync(stream!, options, ct);
                }
                else if (stream is not null)
                {
                    session.AttachInput(stream);
                }

                T result = await read(session);
                if (session.HasInput)
                {
                    await session.DetachInputAsync();
                }
                _cache.ReturnSession((source.Id, options), session);
                session = null;
                return result;
            }
            finally
            {
                if (session is not null)
                {
                    await session.DisposeAsync();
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
