// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana;
using Mediana.Codecs;
using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.Formats;
using Mediana.Streaming.Hls;

namespace Cotton.Streaming
{
    internal static class HlsCopyPlan
    {
        public static HlsVodOptions Options(MediaEngine engine, int videoIndex, EncodedStreamInfo? audio,
            IIndexedPacketTimingReader? reader = null)
        {
            bool encodeAudio = audio is not null && !(reader is null ? CanCopyAudio(audio) : CanCopyAudio(reader, audio));
            return new()
            {
                VideoMode = HlsTrackMode.Copy,
                VideoStreamIndex = videoIndex,
                AudioStreamIndex = audio?.StreamIndex,
                AudioMode = encodeAudio ? HlsTrackMode.Encode : HlsTrackMode.Automatic,
                AacPreparation = audio is null ? null : new HlsAacPreparation(engine)
                {
                    Channels = 2,
                    Encoder = new() { BitRate = HlsRenditionProfile.Plan(HlsRendition.Source).AudioBitRate },
                },
                RequireAac = true,
                Transport = new() { MaximumOutputBytes = HlsSegmentBuffer.MaximumBytes },
                Planning = new() { TargetDuration = VideoTranscoder.TargetDuration },
            };
        }

        public static bool CanCopyAudio(IIndexedPacketTimingReader reader, EncodedStreamInfo audio) =>
            CanCopyAudio(audio)
            && (reader is IIndexedDecodeTimingReader || reader.GetPacketTiming(audio.StreamIndex, 0).DecodeTime.HasValue)
            && (reader as IContainerPresentationReader)?.GetPresentationRange(audio.StreamIndex) is null;

        public static bool CanCopyAudio(EncodedStreamInfo audio)
        {
            if (audio.CodecId != "aac" || (audio.Format != StreamFormats.Aac && audio.Format != StreamFormats.AacAdts))
            {
                return false;
            }
            return new AacStreamMetadataReader().Read(audio) is AudioStreamMetadata { CodecProfile.Name: "LC", ChannelCount: 1 or 2 };
        }

        public static bool CanCopyVideo(EncodedStreamInfo video) =>
            video.CodecId == "h264" && (video.Format == StreamFormats.Avc || video.Format == StreamFormats.AvcAnnexBAccessUnit)
            && new H264StreamMetadataReader().Read(video) is VideoStreamMetadata metadata
            && metadata.Configurations.All(config => config is H264SequenceMetadata
            {
                ProfileIdc: 66 or 77 or 100, LevelIdc: <= 51, IsProgressive: true,
                LumaBitDepth: 8, ChromaBitDepth: 8, ChromaSampling: VideoChromaSampling.Sampling420,
            });

        public static async Task<HlsRenditionPlan?> TryCreateAsync(IIndexedPacketTimingReader reader,
            EncodedStreamInfo video, (int StreamIndex, AudioFormat? Format)? audio, IReadOnlyList<MediaTimeRange> encoded,
            MediaBufferAllocator allocator, CancellationToken token)
        {
            if (encoded.Count == 0 || !CanCopyVideo(video) || reader is not IIndexedPacketRangeReader ranges)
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
            HlsCopyBudget budget = new(reader, ranges, video, audio);
            int? bandwidth = await budget.GetBandwidthAsync(firstPackets, segments, token);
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
                    && HlsManifestBuilder.Seconds(new(start, pts)) >= HlsManifestBuilder.SegmentDurationSeconds)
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
    }
}
