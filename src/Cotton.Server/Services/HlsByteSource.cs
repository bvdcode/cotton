// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Cotton.Server.Services
{
    internal class HlsByteSource(Stream stream) : IRandomAccessByteSource
    {
        private const int BufferSize = 256 * 1024;
        private readonly long _length = stream.Length;
        private Stream? _input = stream;
        private HlsProbeBuffer? _probe = new();
        private long _position;

        public long? Length => _length;

        internal void Attach(Stream input)
        {
            if (_input is not null)
            {
                throw new InvalidOperationException("The HLS input already has an attached stream.");
            }

            _input = input;
            _probe = new();
        }

        internal void BeginStreaming()
        {
            if (_probe is not null && _input is not null)
            {
                _probe = null;
                _input = new BufferedStream(_input, BufferSize);
            }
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
            if (_probe is not null)
            {
                return _probe.ReadAsync(input, offset, destination, cancellationToken);
            }
            if (input.Position != offset)
            {
                input.Position = offset;
            }

            return input.ReadAsync(destination, cancellationToken);
        }

        internal ValueTask DetachAsync()
        {
            Stream? input = _input;
            _input = null;
            _probe = null;
            return input?.DisposeAsync() ?? ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() => DetachAsync();
    }
}
