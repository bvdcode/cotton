// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Cotton.Server.Services
{
    internal class HlsCopyBudget(IIndexedPacketTimingReader reader, IIndexedPacketRangeReader ranges,
        EncodedStreamInfo video, (int StreamIndex, AudioFormat? Format)? audio)
    {
        private const int TransportPacketBytes = 188;
        private const int PayloadBytes = TransportPacketBytes - 4;
        private const int PesHeaderBytes = 19;
        private const int ClockBytes = 8;
        private const int AccessUnitDelimiterBytes = 6;
        private const int AacFrameSamples = 1024;
        private const int ClockPacketsPerSecond = 25;
        private const int TablePackets = 2;
        private long _audioIndex;

        public async Task<int?> GetBandwidthAsync(IReadOnlyList<long> firstPackets,
            IReadOnlyList<MediaTimeRange> segments, CancellationToken token)
        {
            double duration = HlsManifestBuilder.Seconds(new(segments[0].Start, segments[^1].End));
            if (WholeStreamBytes(duration) is double total && total <= HlsSegmentBuffer.MaximumBytes)
            {
                return Bandwidth(total, duration);
            }

            int peak = 0;
            for (int index = 0; index < segments.Count; index++)
            {
                MediaTimeRange segment = segments[index];
                double seconds = HlsManifestBuilder.Seconds(segment);
                long end = index + 1 < firstPackets.Count ? firstPackets[index + 1] : reader.GetPacketCount(video.StreamIndex);
                long? videoBytes = await VideoBytesAsync(firstPackets[index], end, token);
                if (seconds <= 0 || videoBytes is null)
                {
                    return null;
                }

                double fixedBytes = videoBytes.Value + ProgramBytes(seconds);
                double? audioBytes = audio switch
                {
                    null => 0,
                    { Format: AudioFormat format } => EncodedAudioBytes(format.SampleRate, seconds),
                    { } track => await CopiedAudioBytesAsync(track.StreamIndex, segment,
                        HlsSegmentBuffer.MaximumBytes - fixedBytes, token),
                };
                double? bytes = fixedBytes + audioBytes;
                if (bytes is null or > HlsSegmentBuffer.MaximumBytes)
                {
                    return null;
                }
                peak = Math.Max(peak, Bandwidth(bytes.Value, seconds));
            }
            return peak;
        }

        // If even the complete program fits, no individual segment needs a second pass over packet headers.
        private double? WholeStreamBytes(double seconds)
        {
            ContainerPacketIndexInfo? index = CompleteIndex(video.StreamIndex);
            if (index is null)
            {
                return null;
            }
            double? audioBytes = audio switch
            {
                null => 0,
                { Format: AudioFormat format } => EncodedAudioBytes(format.SampleRate, seconds),
                { } track when CompleteIndex(track.StreamIndex) is { } aac =>
                    TransportBytes(aac.PayloadBytes + AdtsFrameHeader.ByteLength * aac.PacketCount, aac.PacketCount),
                _ => null,
            };
            return VideoBytes(index.PayloadBytes, index.PacketCount) + audioBytes + ProgramBytes(seconds);
        }

        private ContainerPacketIndexInfo? CompleteIndex(int stream)
        {
            ContainerPacketIndexInfo? index = reader.Info.StreamInfo?.GetValueOrDefault(stream)?.PacketIndex;
            return index is { PacketCount: > 0, PayloadBytes: <= HlsSegmentBuffer.MaximumBytes }
                && index.PacketCount <= index.PayloadBytes
                && index.PacketCount == reader.GetPacketCount(stream) ? index : null;
        }

        private async ValueTask<long?> VideoBytesAsync(long start, long end, CancellationToken token)
        {
            long bytes = 0;
            for (long packet = start; packet < end; packet++)
            {
                int? size = await ranges.GetPacketSizeAsync(video.StreamIndex, packet, token);
                if (size is not > 0)
                {
                    return null;
                }
                bytes += VideoBytes(size.Value, 1);
                if (bytes > HlsSegmentBuffer.MaximumBytes)
                {
                    return null;
                }
            }
            return bytes;
        }

        private long VideoBytes(long size, long count)
        {
            // The writer expands both three-byte Annex B start codes and short avcC lengths to four bytes.
            int prefixBytes = video.Format == StreamFormats.AvcAnnexBAccessUnit
                ? 3
                : (video.Configuration.Span[4] & 3) + 1;
            long maximumNalCount = size / (prefixBytes + 1);
            long framed = size + maximumNalCount * (4 - prefixBytes)
                + count * (AccessUnitDelimiterBytes + 2L * video.Configuration.Length);
            return TransportBytes(framed, count) + count * TablePackets * TransportPacketBytes;
        }

        private async ValueTask<long?> CopiedAudioBytesAsync(int stream, MediaTimeRange segment, double available,
            CancellationToken token)
        {
            long count = reader.GetPacketCount(stream);
            long first = _audioIndex;
            for (; _audioIndex < count; _audioIndex++)
            {
                ContainerPacketTiming timing = reader.GetPacketTiming(stream, _audioIndex, token);
                if (timing.PresentationTime is not MediaTimestamp pts)
                {
                    return null;
                }
                if (pts.CompareTo(segment.End) >= 0)
                {
                    break;
                }
                if (pts.CompareTo(segment.Start) < 0)
                {
                    first = _audioIndex + 1;
                }
            }

            // ADTS bounds each frame, so only a tight segment needs individual audio packet sizes.
            long maximum = (_audioIndex - first) * TransportBytes(AdtsFrameHeader.MaximumFrameBytes);
            if (maximum <= available)
            {
                return maximum;
            }

            long bytes = 0;
            for (long index = first; index < _audioIndex; index++)
            {
                int? size = await ranges.GetPacketSizeAsync(stream, index, token);
                if (size is not > 0)
                {
                    return null;
                }
                bytes += TransportBytes(size.Value + (long)AdtsFrameHeader.ByteLength);
                if (bytes > available)
                {
                    return null;
                }
            }
            return bytes;
        }

        private static double EncodedAudioBytes(int sampleRate, double seconds)
        {
            int bitRate = HlsRenditionProfile.Plan(HlsRendition.Source).AudioBitRate;
            long frameBytes = (long)Math.Ceiling(bitRate * (double)AacFrameSamples / (8 * sampleRate));
            double frames = Math.Ceiling(seconds * sampleRate / AacFrameSamples) + 2;
            return frames * TransportBytes(frameBytes + AdtsFrameHeader.ByteLength);
        }

        // Reserve PAT and PMT alongside each 40 ms program clock update.
        private static double ProgramBytes(double seconds) =>
            (1 + Math.Ceiling(seconds * ClockPacketsPerSecond)) * (1 + TablePackets) * TransportPacketBytes;

        private static long TransportBytes(long bytes, long packets = 1) =>
            (bytes + packets * (PesHeaderBytes + ClockBytes + PayloadBytes - 1)) / PayloadBytes * TransportPacketBytes;

        internal static int Bandwidth(double bytes, double seconds) =>
            (int)Math.Clamp(Math.Ceiling(bytes * 8 / seconds), 1, int.MaxValue);
    }
}
