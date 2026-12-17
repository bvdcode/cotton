// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana;
using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.Formats;
using Mediana.Streaming.Hls;
using Microsoft.Extensions.Logging;
using System.Runtime.CompilerServices;

namespace Cotton.Streaming
{
    internal class HlsCopyPlan(HlsVodSchedule schedule, HlsVideoPlan plan)
    {
        public HlsVideoPlan Plan { get; } = plan;

        public long SizeBytes { get; } = schedule.SegmentCount * (long)(
            Unsafe.SizeOf<MediaTimeRange>() + Unsafe.SizeOf<HlsVideoWindow>() + sizeof(long) +
            (schedule is HlsVodPlan
                ? Unsafe.SizeOf<MediaDuration>() + 2 * Unsafe.SizeOf<IndexedPacketRange?>() + Unsafe.SizeOf<MpegTsSizeEstimate>()
                : sizeof(int)));

        public async Task<byte[]> WriteSegmentAsync(HlsRenditionPlan rendition, int number, CancellationToken token)
        {
            HlsRenditionPlan current = Plan.Renditions[0];
            if (current.ResetTransport != rendition.ResetTransport || current.SegmentCount != rendition.SegmentCount
                || current.Segments[number] != rendition.Segments[number])
            {
                throw new InvalidDataException("The HLS copy schedule has changed.");
            }

            using HlsSegmentBuffer output = new();
            await schedule.WriteSegmentAsync(number, output, token);
            return output.ToArray();
        }

        public static HlsVodOptions Options(MediaEngine engine, int videoIndex, EncodedStreamInfo? audio,
            IIndexedPacketTimingReader? reader = null)
        {
            bool encodeAudio = audio is not null && !CanCopyAudio(audio, reader);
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

        public static bool CanCopyAudio(EncodedStreamInfo audio, IIndexedPacketTimingReader? reader)
        {
            if (audio.CodecId != "aac" || (audio.Format != StreamFormats.Aac && audio.Format != StreamFormats.AacAdts))
            {
                return false;
            }
            return new AacStreamMetadataReader().Read(audio) is AudioStreamMetadata { CodecProfile.Name: "LC", ChannelCount: 1 or 2 }
                && (reader is null or IIndexedDecodeTimingReader || reader.GetPacketTiming(audio.StreamIndex, 0).DecodeTime.HasValue)
                && (reader as IContainerPresentationReader)?.GetPresentationRange(audio.StreamIndex) is null;
        }

        public static bool CanCopyVideo(EncodedStreamInfo video) =>
            video.CodecId == "h264" && (video.Format == StreamFormats.Avc || video.Format == StreamFormats.AvcAnnexBAccessUnit)
            && new H264StreamMetadataReader().Read(video) is VideoStreamMetadata metadata
            && metadata.Configurations.All(config => config is H264SequenceMetadata
            {
                ProfileIdc: 66 or 77 or 100, LevelIdc: <= 51, IsProgressive: true,
                LumaBitDepth: 8, ChromaBitDepth: 8, ChromaSampling: VideoChromaSampling.Sampling420,
            });

        public static async ValueTask<HlsCopyPlan?> TryCreateAsync(IIndexedPacketTimingReader reader,
            MediaEngine engine, MediaBufferAllocator allocator, ILogger? logger, CancellationToken token)
        {
            EncodedStreamInfo? video = reader.Streams.FirstOrDefault(stream => stream.Kind == MediaKind.Video);
            if (video is null || !CanCopyVideo(video) || reader is not IIndexedPacketRangeReader)
            {
                return null;
            }

            EncodedStreamInfo? audio = reader.Streams.FirstOrDefault(stream => stream.Kind == MediaKind.Audio);
            if (audio is not null && reader.GetPacketCount(audio.StreamIndex) == 0)
            {
                audio = null;
            }

            HlsVodOptions options = Options(engine, video.StreamIndex, audio, reader);
            try
            {
                HlsVodPlan schedule = await HlsVodPlanner.CreateAsync(reader, allocator, options, token);
                MediaTimeRange[] segments = schedule.Segments.Select(TransportInterval).ToArray();
                return Create(schedule, options, segments, schedule.AudioEncoding, token);
            }
            catch (NotSupportedException ex)
            {
                logger?.LogDebug(ex, "The indexed track cannot be copied to HLS.");
                return null;
            }
        }

        private static MediaTimeRange TransportInterval(HlsVodSegment segment)
        {
            MediaTimestamp start = segment.Video.Start.Rescale(segment.Duration.TimeBase, TimestampRounding.NearestEven);
            return new(start, new MediaTimestamp(checked(start.Value + segment.Duration.Value), start.TimeBase));
        }

        public static HlsCopyPlan Create(HlsVodSchedule schedule, HlsVodOptions options, MediaTimeRange[] segments,
            HlsAacEncoding? encoding, CancellationToken token)
        {
            HlsVodBandwidth rates = schedule.CalculateBandwidth(token);
            bool resetTransport = schedule is HlsDeferredVodPlan || encoding is not null;
            HlsRenditionPlan original = new(HlsRendition.Original, "Original", rates.Peak, Array.AsReadOnly(segments),
                resetTransport, rates.Average, independentSegments: schedule is HlsVodPlan { IndependentSegments: true });
            HlsVideoPlan plan = new(options.VideoStreamIndex,
                options.AudioStreamIndex is int audio ? (audio, encoding?.InputFormat) : null, [original]);
            return new(schedule, plan);
        }
    }
}
