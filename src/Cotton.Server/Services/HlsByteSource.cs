// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Cotton.Server.Services
{
    internal class HlsByteSource(Stream stream) : IRandomAccessByteSource
    {
        private const int BufferSize = 256 * 1024;
        private readonly long _length = stream.Length;
        private Stream? _input = new BufferedStream(stream, BufferSize);
        private long _position;

        public long? Length => _length;

        internal void Attach(Stream input)
        {
            if (_input is not null)
            {
                throw new InvalidOperationException("The HLS input already has an attached stream.");
            }

            _input = new BufferedStream(input, BufferSize);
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
            if (input.Position != offset)
            {
                input.Position = offset;
            }

            return input.ReadAsync(destination, cancellationToken);
        }

        internal async Task<T> ReadSparseAsync<T>(Func<Task<T>> read, CancellationToken cancellationToken)
        {
            if (_input is not BufferedStream buffered)
            {
                throw new InvalidOperationException("HLS packet inspection requires an attached buffered stream.");
            }

            await buffered.FlushAsync(cancellationToken);
            _input = buffered.UnderlyingStream;
            try
            {
                return await read();
            }
            finally
            {
                _input = buffered;
            }
        }

        internal ValueTask DetachAsync()
        {
            Stream? input = _input;
            _input = null;
            return input?.DisposeAsync() ?? ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() => DetachAsync();
    }
}
