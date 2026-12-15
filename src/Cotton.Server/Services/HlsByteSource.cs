// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Cotton.Server.Services
{
    internal class HlsByteSource(Stream stream) : IRandomAccessByteSource
    {
        private readonly long _length = stream.Length;
        private Stream? _input = stream;
        private HlsProbeBuffer? _probe;
        private HlsPlaybackBuffer? _playback;
        private long _position;

        public long? Length => _length;

        internal void Attach(Stream input)
        {
            if (_input is not null)
            {
                throw new InvalidOperationException("The HLS input already has an attached stream.");
            }

            _input = input;
        }

        internal void BeginStreaming()
        {
            _probe = null;
            _playback ??= new();
        }

        public async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            int read = await ReadAtAsync(_position, destination, cancellationToken);
            _position += read;
            return read;
        }

        public ValueTask<int> ReadAtAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            cancellationToken.ThrowIfCancellationRequested();
            if (offset >= _length || destination.IsEmpty)
            {
                return ValueTask.FromResult(0);
            }

            Stream input = _input ?? throw new InvalidOperationException("The HLS input has no attached stream.");
            if (_playback is not null)
            {
                return _playback.ReadAsync(input, offset, destination, cancellationToken);
            }

            _probe ??= new();
            return _probe.ReadAsync(input, offset, destination, cancellationToken);
        }

        internal ValueTask DetachAsync()
        {
            Stream? input = _input;
            _input = null;
            _probe = null;
            _playback = null;
            return input?.DisposeAsync() ?? ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() => DetachAsync();
    }
}
