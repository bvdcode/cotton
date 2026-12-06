// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Timing;

namespace Cotton.Server.IntegrationTests
{
    internal class HlsMisflaggedSyncPacketReader(IIndexedPacketTimingReader reader)
        : IIndexedPacketTimingReader, IIndexedDecodeTimingReader
    {
        public ContainerInfo Info => reader.Info;
        public IReadOnlyList<EncodedStreamInfo> Streams => reader.Streams;
        public long GetPacketCount(int streamIndex) => reader.GetPacketCount(streamIndex);
        public ContainerPacketTiming GetPacketTiming(int streamIndex, long packetIndex, CancellationToken ct) =>
            reader.GetPacketTiming(streamIndex, packetIndex, ct);
        public MediaTimestamp? GetDecodeTime(int streamIndex, long packetIndex, CancellationToken ct) =>
            (reader as IIndexedDecodeTimingReader)?.GetDecodeTime(streamIndex, packetIndex, ct)
            ?? reader.GetPacketTiming(streamIndex, packetIndex, ct).DecodeTime;
        public ContainerSeekPoint? FindSeekPoint(int streamIndex, MediaTimestamp target, long beforePacketIndex, CancellationToken ct) =>
            reader.FindSeekPoint(streamIndex, target, beforePacketIndex, ct);

        public ValueTask<MediaPacket> ReadPacketAtAsync(int streamIndex, long packetIndex, CancellationToken ct) =>
            reader.ReadPacketAtAsync(streamIndex, packetIndex == 0 ? 0 : 1, ct);

        public ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken ct) => reader.ReadPacketAsync(ct);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
