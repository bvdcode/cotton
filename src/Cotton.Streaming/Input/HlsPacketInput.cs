// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana;
using Mediana.Containers;
using Mediana.Core.Memory;
using Microsoft.Extensions.Logging;

namespace Cotton.Streaming
{
    internal class HlsPacketInput(HlsByteSource source, ContainerSession session, IIndexedPacketTimingReader container,
        MediaBufferAllocator allocator) : HlsIndexedInput(source, session, allocator)
    {
        public ContainerSession Session { get; } = session;
        public IIndexedPacketTimingReader Container { get; } = container;

        public override async ValueTask<HlsCopyPlan?> GetCopyAsync(MediaEngine engine, ILogger? logger, CancellationToken token) =>
            Copy ??= await HlsCopyPlan.TryCreateAsync(Container, engine, Allocator, logger, token);
    }
}
