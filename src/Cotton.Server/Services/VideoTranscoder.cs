// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Previews;
using Mediana;
using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.IO;
using Mediana.Processing;

namespace Cotton.Server.Services
{
    public class VideoTranscoder
    {
        public const string SegmentContentType = "video/mp2t";

        private const int BufferBudgetBytes = 256 * 1024 * 1024;
        private static readonly MediaDuration TargetDuration = new(HlsManifestBuilder.SegmentDurationSeconds, new TimeBase(1, 1));

        private static readonly MediaEngine Engine = MediaDecoderRegistry.CreateBuilder()
            .AddContainerWriter(new MpegTsWriterFactory())
            .Build();

        internal async Task<HlsVideoPlan> PlanAsync(IRandomAccessByteSource input, CancellationToken cancellationToken)
        {
            MediaBufferAllocator allocator = new(BufferBudgetBytes);
            await using ContainerSession container = await Engine.OpenContainerAsync(
                input, allocator, new MediaOpenOptions(), cancellationToken);

            EncodedStreamInfo video = container.Streams.FirstOrDefault(stream => stream.Kind == MediaKind.Video)
                ?? throw new NotSupportedException("The container has no video track.");
            RequireDecoder(video);
            ContainerStreamInfo? videoInfo = container.Info.StreamInfo?.GetValueOrDefault(video.StreamIndex);
            FrameRate? frameRate = videoInfo?.NominalFrameRate ?? videoInfo?.AverageFrameRate;
            EncodedStreamInfo? audio = container.Streams.FirstOrDefault(stream => stream.Kind == MediaKind.Audio);
            using VideoSegmentPlan segments = container.PlanVideoSegments(video.StreamIndex, TargetDuration, allocator, cancellationToken);
            IReadOnlyList<MediaTimeRange> windows = Array.AsReadOnly(segments.ToArray());
            if (audio is null || container.GetPacketCount(audio.StreamIndex) == 0)
            {
                return new HlsVideoPlan(video.StreamIndex, null, windows, frameRate);
            }

            await using AudioSession session = Engine.OpenAudio(container, audio.StreamIndex, cancellationToken);
            using AudioFrame first = await session.ReadFrameAsync(cancellationToken)
                ?? throw new InvalidDataException("The audio track contains no decoded samples.");
            return new HlsVideoPlan(video.StreamIndex, (audio.StreamIndex, first.Format), windows, frameRate);
        }

        internal async Task<byte[]> TranscodeSegmentAsync(
            IRandomAccessByteSource input, HlsVideoPlan plan, int segmentIndex, HlsRendition rendition, CancellationToken cancellationToken)
        {
            HlsRenditionProfile.EncoderPlan profile = HlsRenditionProfile.Plan(rendition);
            MediaTimeRange interval = plan.Segments[segmentIndex];
            H264EncoderFactory encoder = new(new H264EncoderOptions
            {
                Quantizer = profile.Quantizer,
                EntropyCoding = H264EntropyCoding.Cabac,
            });
            List<MediaTrackRequest> tracks =
            [
                new VideoEncodingRequest(plan.VideoStreamIndex, 0, encoder, new VideoPreparationOptions
                {
                    MaximumWidth = profile.MaximumWidth,
                    MaximumHeight = profile.MaximumHeight,
                    OutputPixelFormat = VideoPixelFormat.Yuv420P8,
                    RgbConversion = new(),
                }, outputTimeBase: interval.Start.TimeBase, intervalAlignment: VideoIntervalAlignment.CompleteFrames)
                {
                    OverlapPreparation = Environment.ProcessorCount > 1,
                },
            ];
            if (plan.Audio is { } audio)
            {
                tracks.Add(new AudioEncodingRequest(audio.StreamIndex, 1, new AacEncoderFactory(new AacEncoderOptions
                {
                    BitRate = profile.AudioBitRate,
                }), channels: 2, packetSelection: interval)
                {
                    GapFill = new AudioGapFillOptions(audio.Format),
                });
            }

            MediaBufferAllocator allocator = new(BufferBudgetBytes);
            using HlsSegmentBuffer output = new();
            await Engine.ProcessAsync(input, output, "mpegts", tracks, allocator,
                new MediaProcessingOptions { Selection = interval }, cancellationToken);
            return output.ToArray();
        }

        private static void RequireDecoder(EncodedStreamInfo stream)
        {
            if (!MediaDecoderRegistry.SupportsDecoding(stream))
            {
                throw new NotSupportedException($"The codec '{stream.CodecId}' is not supported for streaming.");
            }
        }
    }
}
