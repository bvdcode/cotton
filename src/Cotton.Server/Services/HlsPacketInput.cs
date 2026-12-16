// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana;
using Mediana.Containers;
using Mediana.Core.Memory;

namespace Cotton.Server.Services
{
    internal class HlsPacketInput(HlsByteSource source, ContainerSession session, IIndexedPacketTimingReader container,
        MediaBufferAllocator allocator) : HlsIndexedInput(source, session, allocator)
    {
        public ContainerSession Session { get; } = session;
        public IIndexedPacketTimingReader Container { get; } = container;
    }
}
