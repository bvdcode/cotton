// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Cotton.Server.Services
{
    // Planning needs the same packet index that the session owns for decoding.
    internal class HlsContainerFactory(IContainerReaderFactory reader) : IContainerReaderFactory
    {
        public string ImplementationId => reader.ImplementationId;
        public int ProbeLength => reader.ProbeLength;
        public bool CanRead(ReadOnlySpan<byte> prefix) => reader.CanRead(prefix);
        public IIndexedPacketTimingReader? Index { get; private set; }

        public async ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            IContainerReader container = await reader.OpenAsync(source, allocator, cancellationToken);
            if (container is not IIndexedPacketTimingReader index)
            {
                await container.DisposeAsync();
                throw new NotSupportedException("HLS requires indexed packet timing.");
            }
            Index = index;
            return index;
        }
    }
}
