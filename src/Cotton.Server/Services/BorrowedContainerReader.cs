// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;

namespace Cotton.Server.Services
{
    internal class BorrowedContainerReader(IContainerReader reader) : IContainerReader
    {
        public ContainerInfo Info => reader.Info;
        public IReadOnlyList<EncodedStreamInfo> Streams => reader.Streams;
        public ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default) =>
            reader.ReadPacketAsync(cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
