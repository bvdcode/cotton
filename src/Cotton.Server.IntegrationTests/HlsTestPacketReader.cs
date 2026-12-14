// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Timing;

namespace Cotton.Server.IntegrationTests
{
    internal class HlsTestPacketReader(IIndexedPacketTimingReader reader, IIndexedPacketRangeReader ranges)
        : IIndexedPacketTimingReader, IIndexedDecodeTimingReader, IIndexedPacketRangeReader
    {
        public bool InspectedLaterPacket { get; private set; }
        public bool ReplaceLaterKeyFrames { get; init; }
        public Dictionary<(int Stream, long Packet), int?> Sizes { get; } = [];

        public ContainerInfo Info { get; init; } = reader.Info;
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

        public ValueTask<int?> GetPacketSizeAsync(int streamIndex, long packetIndex, CancellationToken ct)
        {
            if (Sizes.TryGetValue((streamIndex, packetIndex), out int? size))
            {
                return ValueTask.FromResult(size);
            }
            return ranges.GetPacketSizeAsync(streamIndex, SourceIndex(packetIndex), ct);
        }

        private long SourceIndex(long index) => ReplaceLaterKeyFrames && index > 0 ? 1 : index;

        public ValueTask<int> ReadPacketRangeAtAsync(int streamIndex, long packetIndex, int offset,
            Memory<byte> destination, CancellationToken ct)
        {
            InspectedLaterPacket |= packetIndex > 0;
            return ranges.ReadPacketRangeAtAsync(streamIndex, SourceIndex(packetIndex), offset, destination, ct);
        }

        public ValueTask<int> ReadPacketPrefixAtAsync(int streamIndex, long packetIndex, Memory<byte> destination, CancellationToken ct) =>
            ReadPacketRangeAtAsync(streamIndex, packetIndex, 0, destination, ct);

        public ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken ct) => reader.ReadPacketAsync(ct);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
