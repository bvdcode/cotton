// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.Formats;

namespace Cotton.Server.Services
{
    internal static class HlsCopyPlan
    {
        public static bool CanCopyAudio(IIndexedPacketTimingReader reader, EncodedStreamInfo audio)
        {
            if (audio.CodecId != "aac" || (audio.Format != StreamFormats.Aac && audio.Format != StreamFormats.AacAdts))
            {
                return false;
            }
            return new AacStreamMetadataReader().Read(audio) is AudioStreamMetadata { CodecProfile.Name: "LC", ChannelCount: 1 or 2 }
                && (reader is IIndexedDecodeTimingReader || reader.GetPacketTiming(audio.StreamIndex, 0).DecodeTime.HasValue)
                && (reader as IContainerPresentationReader)?.GetPresentationRange(audio.StreamIndex) is null;
        }

        private static bool CanCopyVideo(EncodedStreamInfo video) =>
            video.CodecId == "h264" && video.Format == StreamFormats.Avc
            && new H264StreamMetadataReader().Read(video) is VideoStreamMetadata metadata
            && metadata.Configurations.All(config => config is H264SequenceMetadata
            {
                ProfileIdc: 66 or 77 or 100, LevelIdc: <= 51, IsProgressive: true,
                LumaBitDepth: 8, ChromaBitDepth: 8, ChromaSampling: VideoChromaSampling.Sampling420,
            });

        public static async Task<HlsRenditionPlan?> TryCreateAsync(IIndexedPacketTimingReader reader,
            EncodedStreamInfo video, IReadOnlyList<MediaTimeRange> encoded, MediaBufferAllocator allocator, CancellationToken token)
        {
            if (encoded.Count == 0 || !CanCopyVideo(video))
            {
                return null;
            }

            MediaTimestamp start = encoded[0].Start;
            MediaTimestamp end = encoded[^1].End;
            int stream = video.StreamIndex;
            ContainerPacketTiming first = reader.GetPacketTiming(stream, 0, token);
            if (first.IsKeyFrame != true || first.PresentationTime != start ||
                (first.DecodeTime is null && reader is not IIndexedDecodeTimingReader))
            {
                return null;
            }

            List<long> firstPackets = [0];
            List<MediaTimeRange> segments = [];
            if (!CollectBoundaries(reader, stream, start, end, firstPackets, segments, token))
            {
                return null;
            }
            int? bandwidth = EstimateBandwidth(reader.Info, start, end, segments);
            if (bandwidth is not int bitsPerSecond)
            {
                return null;
            }

            H264RandomAccessInspector inspector = new(video);
            foreach (long packetIndex in firstPackets)
            {
                RandomAccessInspection inspection = await IndexedRandomAccessInspection.InspectAsync(
                    reader, stream, packetIndex, inspector, allocator, token);
                if (inspection != RandomAccessInspection.Independent)
                {
                    return null;
                }
            }

            return new(HlsRendition.Original, "Original", bitsPerSecond, segments.AsReadOnly());
        }

        private static bool CollectBoundaries(IIndexedPacketTimingReader reader, int stream, MediaTimestamp start,
            MediaTimestamp end, List<long> firstPackets, List<MediaTimeRange> segments, CancellationToken token)
        {
            long count = reader.GetPacketCount(stream);
            MediaTimestamp latest = start;
            for (long index = 0; index < count; index++)
            {
                ContainerPacketTiming timing = reader.GetPacketTiming(stream, index, token);
                if (timing.PresentationTime is not MediaTimestamp pts || pts.CompareTo(start) < 0 || pts.CompareTo(end) >= 0)
                {
                    return false;
                }
                if (index > 0 && timing.IsKeyFrame == true && pts.CompareTo(latest) > 0
                    && Seconds(start, pts) >= HlsManifestBuilder.SegmentDurationSeconds)
                {
                    firstPackets.Add(index);
                    segments.Add(new(start, pts));
                    start = pts;
                }
                if (pts.CompareTo(latest) > 0)
                {
                    latest = pts;
                }
            }
            segments.Add(new(start, end));
            return true;
        }

        private static int? EstimateBandwidth(ContainerInfo info, MediaTimestamp start, MediaTimestamp end, List<MediaTimeRange> segments)
        {
            double totalSeconds = Seconds(start, end);
            long bytes = info.StreamInfo?.Values.Sum(info => info.PacketIndex?.PayloadBytes ?? 0) ?? 0;
            if (bytes <= 0 || totalSeconds <= 0)
            {
                return null;
            }
            double bandwidth = bytes * 8d / totalSeconds + HlsRenditionProfile.Plan(HlsRendition.Source).AudioBitRate;
            if (segments.Any(segment => Seconds(segment.Start, segment.End) * bandwidth / 8 >= HlsSegmentBuffer.MaximumBytes))
            {
                return null;
            }
            return (int)Math.Clamp(Math.Ceiling(bandwidth), 1, int.MaxValue);
        }

        private static double Seconds(MediaTimestamp start, MediaTimestamp end)
        {
            MediaDuration duration = new MediaTimeRange(start, end).Duration;
            return duration.Value * (double)duration.TimeBase.Numerator / duration.TimeBase.Denominator;
        }
    }
}
