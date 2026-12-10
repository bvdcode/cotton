// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core.Memory;

namespace Cotton.Server.Services
{
    internal class HlsIndexedInput(HlsByteSource source, IIndexedPacketTimingReader container, MediaBufferAllocator allocator) : IAsyncDisposable
    {
        public IIndexedPacketTimingReader Container { get; } = container;
        public MediaBufferAllocator Allocator { get; } = allocator;
        public long SizeBytes => Math.Max(1, Allocator.AllocatedBytes);

        public void Attach(Stream stream) => source.Attach(stream);

        public ValueTask DetachAsync() => source.DetachAsync();

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Container.DisposeAsync();
            }
            finally
            {
                await source.DisposeAsync();
                GC.SuppressFinalize(this);
            }
        }
    }
}
