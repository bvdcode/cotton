// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Concurrency;

namespace Cotton.Streaming
{
    /// <summary>
    /// Coordinates HLS work ownership and process-wide media processing concurrency.
    /// </summary>
    internal class HlsTranscodeCoordinator
    {
        private readonly SemaphoreSlim _transcodeGate;
        private readonly SemaphoreSlim _probeGate;
        private readonly KeyedAsyncGate<HlsSegmentKey> _segmentGates = new();
        private readonly KeyedAsyncGate<Guid> _manifestGates = new();

        public HlsTranscodeCoordinator(int maxConcurrentTranscodes, int maxConcurrentProbes)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConcurrentTranscodes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConcurrentProbes);
            _transcodeGate = new SemaphoreSlim(maxConcurrentTranscodes, maxConcurrentTranscodes);
            _probeGate = new SemaphoreSlim(maxConcurrentProbes, maxConcurrentProbes);
        }

        public ValueTask<IAsyncDisposable> EnterSegmentAsync(
            HlsSegmentKey cacheKey,
            CancellationToken cancellationToken) =>
            _segmentGates.EnterAsync(cacheKey, cancellationToken);

        public async ValueTask<IAsyncDisposable> EnterTranscodeAsync(
            CancellationToken cancellationToken)
        {
            await _transcodeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new AsyncGateLease(() => _transcodeGate.Release());
        }

        public ValueTask<IAsyncDisposable> EnterManifestAsync(
            Guid manifestId,
            CancellationToken cancellationToken)
        {
            return _manifestGates.EnterAsync(manifestId, cancellationToken);
        }

        public async ValueTask<IAsyncDisposable> EnterProbeAsync(
            CancellationToken cancellationToken)
        {
            await _probeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new AsyncGateLease(() => _probeGate.Release());
        }

        internal int SegmentGateCount => _segmentGates.Count;

        internal int ManifestGateCount => _manifestGates.Count;
    }
}
