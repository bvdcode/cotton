// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Timing;

namespace Cotton.Server.IntegrationTests
{
    internal class HlsMisflaggedSyncPacketReader(IIndexedPacketTimingReader reader, IIndexedPacketRangeReader ranges)
        : IIndexedPacketTimingReader, IIndexedDecodeTimingReader, IIndexedPacketRangeReader
    {
        public bool InspectedLaterPacket { get; private set; }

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
            throw new InvalidOperationException("HLS boundary planning must use packet ranges.");

        public ValueTask<int?> GetPacketSizeAsync(int streamIndex, long packetIndex, CancellationToken ct) =>
            ranges.GetPacketSizeAsync(streamIndex, packetIndex == 0 ? 0 : 1, ct);

        public ValueTask<int> ReadPacketRangeAtAsync(int streamIndex, long packetIndex, int offset,
            Memory<byte> destination, CancellationToken ct)
        {
            InspectedLaterPacket |= packetIndex > 0;
            return ranges.ReadPacketRangeAtAsync(streamIndex, packetIndex == 0 ? 0 : 1, offset, destination, ct);
        }

        public ValueTask<int> ReadPacketPrefixAtAsync(int streamIndex, long packetIndex, Memory<byte> destination, CancellationToken ct) =>
            ReadPacketRangeAtAsync(streamIndex, packetIndex, 0, destination, ct);

        public ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken ct) => reader.ReadPacketAsync(ct);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
