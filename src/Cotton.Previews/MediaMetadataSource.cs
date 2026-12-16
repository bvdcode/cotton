// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Cotton.Previews
{
    internal class MediaMetadataSource(Stream stream) : IRandomAccessByteSource
    {
        private readonly RandomAccessStreamByteSource _source = new(stream, leaveOpen: true);

        public long? Length => _source.Length;

        public ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default) =>
            ReadCoreAsync(null, destination, cancellationToken);

        public ValueTask<int> ReadAtAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default) =>
            ReadCoreAsync(offset, destination, cancellationToken);

        private async ValueTask<int> ReadCoreAsync(long? offset, Memory<byte> destination, CancellationToken ct)
        {
            try
            {
                int read = offset.HasValue
                    ? await _source.ReadAtAsync(offset.Value, destination, ct).ConfigureAwait(false)
                    : await _source.ReadAsync(destination, ct).ConfigureAwait(false);
                if (read == 0 && !destination.IsEmpty && (offset ?? stream.Position) < Length)
                {
                    throw new IOException("Media source ended before its declared length.");
                }
                return read;
            }
            catch (Exception ex) when (ex is EndOfStreamException or InvalidDataException or NotSupportedException)
            {
                throw new IOException("Failed to read the media source.", ex);
            }
        }

        public ValueTask DisposeAsync() => _source.DisposeAsync();
    }
}
