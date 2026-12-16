// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Cotton.Server.Services
{
    internal abstract class HlsIndexedInput(HlsByteSource source, IAsyncDisposable owner, MediaBufferAllocator allocator) : IAsyncDisposable
    {
        public HlsByteSource Source { get; } = source;
        public MediaBufferAllocator Allocator { get; } = allocator;
        public virtual long SizeBytes => Math.Max(1, Allocator.AllocatedBytes);

        public void Attach(Stream stream) => Source.Attach(stream);

        public ValueTask DetachAsync() => Source.DetachAsync();

        public async ValueTask DisposeAsync()
        {
            try
            {
                await owner.DisposeAsync();
            }
            finally
            {
                await Source.DisposeAsync();
                GC.SuppressFinalize(this);
            }
        }
    }
}
