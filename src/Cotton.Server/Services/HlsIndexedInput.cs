// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana;
using Mediana.Containers;
using Mediana.Core.Memory;

namespace Cotton.Server.Services
{
    internal class HlsIndexedInput(HlsByteSource source, ContainerSession session,
        IIndexedPacketTimingReader container, MediaBufferAllocator allocator) : IAsyncDisposable
    {
        public HlsByteSource Source { get; } = source;
        public ContainerSession Session { get; } = session;
        public IIndexedPacketTimingReader Container { get; } = container;
        public MediaBufferAllocator Allocator { get; } = allocator;
        public long SizeBytes => Math.Max(1, Allocator.AllocatedBytes);

        public void Attach(Stream stream) => Source.Attach(stream);

        public ValueTask DetachAsync() => Source.DetachAsync();

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Session.DisposeAsync();
            }
            finally
            {
                await Source.DisposeAsync();
                GC.SuppressFinalize(this);
            }
        }
    }
}
