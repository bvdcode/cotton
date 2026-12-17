// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana;
using Mediana.Core.Memory;
using Microsoft.Extensions.Logging;

namespace Cotton.Streaming
{
    internal abstract class HlsIndexedInput(HlsByteSource source, IAsyncDisposable owner,
        MediaBufferAllocator allocator, HlsCopyPlan? copy = null) : IAsyncDisposable
    {
        public HlsByteSource Source { get; } = source;
        public MediaBufferAllocator Allocator { get; } = allocator;
        protected HlsCopyPlan? Copy { get; set; } = copy;

        public long SizeBytes => Math.Max(1, Allocator.AllocatedBytes) + (Copy?.SizeBytes ?? 0);

        public virtual ValueTask<HlsCopyPlan?> GetCopyAsync(MediaEngine engine, ILogger? logger, CancellationToken token) =>
            ValueTask.FromResult(Copy);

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
