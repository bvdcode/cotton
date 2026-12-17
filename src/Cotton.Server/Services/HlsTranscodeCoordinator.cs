// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Concurrency;
using Cotton.Server.Models.Configuration;
using Microsoft.Extensions.Options;

namespace Cotton.Server.Services
{
    /// <summary>
    /// Coordinates HLS work ownership and process-wide media processing concurrency.
    /// </summary>
    public class HlsTranscodeCoordinator
    {
        private readonly SemaphoreSlim _transcodeGate;
        private readonly SemaphoreSlim _probeGate;
        private readonly KeyedAsyncGate<string> _segmentGates =
            new(StringComparer.Ordinal);
        private readonly KeyedAsyncGate<Guid> _manifestGates = new();

        public HlsTranscodeCoordinator(IOptions<ResourceConcurrencyOptions> options)
        {
            ArgumentNullException.ThrowIfNull(options);
            ResourceConcurrencyOptions value = options.Value;
            value.Validate();
            _transcodeGate = new SemaphoreSlim(value.HlsTranscodes, value.HlsTranscodes);
            _probeGate = new SemaphoreSlim(value.HlsProbes, value.HlsProbes);
        }

        public ValueTask<IAsyncDisposable> EnterSegmentAsync(
            string cacheKey,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrEmpty(cacheKey);
            return _segmentGates.EnterAsync(cacheKey, cancellationToken);
        }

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
