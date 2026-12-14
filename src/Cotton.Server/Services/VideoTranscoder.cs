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
using Mediana.Processing;

namespace Cotton.Server.Services
{
    public class VideoTranscoder
    {
        public const string SegmentContentType = "video/mp2t";

        private const int BufferBudgetBytes = 256 * 1024 * 1024;
        private static readonly MediaDuration TargetDuration = new(HlsManifestBuilder.SegmentDurationSeconds, new TimeBase(1, 1));

        private static readonly (HlsRendition Rendition, string Name, int Bandwidth)[] EncodedRenditions =
        [
            (HlsRendition.Source, "Source", 12_000_000),
            (HlsRendition.High, "1080p", 7_000_000),
            (HlsRendition.Medium, "720p", 3_000_000),
            (HlsRendition.Low, "480p", 1_400_000),
        ];

        private static readonly MediaEngine Engine = MediaDecoderRegistry.CreateBuilder()
            .AddContainerWriter(new MpegTsWriterFactory())
            .Build();

        internal async Task<HlsIndexedInput> OpenInputAsync(HlsByteSource source, CancellationToken cancellationToken)
        {
            MediaBufferAllocator allocator = new(BufferBudgetBytes);
            IIndexedPacketTimingReader? index = null;
            try
            {
                index = await MediaDecoderRegistry.OpenIndexedSourceAsync(source, allocator, cancellationToken);
                return new HlsIndexedInput(source, index, allocator);
            }
            finally
            {
                if (index is null)
                {
                    await source.DisposeAsync();
                }
            }
        }

        internal async Task<HlsVideoPlan> PlanAsync(HlsIndexedInput input, CancellationToken cancellationToken,
            IReadOnlyDictionary<string, string>? metadata = null)
        {
            IIndexedPacketTimingReader container = input.Container;
            EncodedStreamInfo video = container.Streams.FirstOrDefault(stream => stream.Kind == MediaKind.Video)
                ?? throw new NotSupportedException("The container has no video track.");
            using VideoSegmentPlan segments = VideoSegmentPlanner.Create(container, video.StreamIndex, TargetDuration, input.Allocator, cancellationToken);
            if (segments.Count == 0)
            {
                throw new InvalidDataException("The video track contains no playable segments.");
            }

            (int StreamIndex, AudioFormat? Format)? audio = await PlanAudioAsync(input, cancellationToken);
            HlsRenditionPlan? original = await input.Source.ReadSparseAsync(() => HlsCopyPlan.TryCreateAsync(
                container, video, audio, segments, input.Allocator, cancellationToken), cancellationToken);
            IReadOnlyList<HlsRenditionPlan> renditions;
            if (original is not null)
            {
                renditions = [original];
            }
            else
            {
                RequireDecoder(video);
                ContainerStreamInfo? videoInfo = container.Info.StreamInfo?.GetValueOrDefault(video.StreamIndex);
                FrameRate? frameRate = videoInfo?.NominalFrameRate ?? videoInfo?.AverageFrameRate;
                IReadOnlyList<MediaTimeRange> windows = Array.AsReadOnly(segments.ToArray());
                renditions = EncodedRenditions
                    .Where(rendition => HlsRenditionProfile.CanAdvertise(rendition.Rendition, frameRate, metadata))
                    .Select(rendition => new HlsRenditionPlan(rendition.Rendition, rendition.Name, rendition.Bandwidth, windows))
                    .ToArray();
            }

            if (renditions.Count == 0)
            {
                throw new NotSupportedException("The video cannot be encoded at an available resolution.");
            }

            return new HlsVideoPlan(video.StreamIndex, audio, renditions);
        }

        private static async Task<(int StreamIndex, AudioFormat? Format)?> PlanAudioAsync(
            HlsIndexedInput input, CancellationToken cancellationToken)
        {
            IIndexedPacketTimingReader container = input.Container;
            EncodedStreamInfo? audio = container.Streams.FirstOrDefault(stream => stream.Kind == MediaKind.Audio);
            if (audio is null || container.GetPacketCount(audio.StreamIndex) == 0)
            {
                return null;
            }
            if (HlsCopyPlan.CanCopyAudio(container, audio))
            {
                return (audio.StreamIndex, null);
            }

            await using AudioSession session = Engine.OpenAudio(new BorrowedContainerReader(container), input.Allocator,
                audio.StreamIndex, cancellationToken: cancellationToken);
            using AudioFrame first = await session.ReadFrameAsync(cancellationToken)
                ?? throw new InvalidDataException("The audio track contains no decoded samples.");
            return (audio.StreamIndex, first.Format);
        }

        internal async Task<byte[]> TranscodeSegmentAsync(
            HlsIndexedInput input, HlsVideoPlan plan, HlsRenditionPlan rendition, int segmentIndex, CancellationToken cancellationToken)
        {
            MediaTimeRange interval = rendition.Segments[segmentIndex];
            List<MediaTrackRequest> tracks = [];
            int audioBitRate;
            if (rendition.Rendition == HlsRendition.Original)
            {
                tracks.Add(new PacketCopyRequest(plan.VideoStreamIndex, 0, PacketCopyAlignment.PresentationStarts));
                audioBitRate = HlsRenditionProfile.Plan(HlsRendition.Source).AudioBitRate;
            }
            else
            {
                HlsRenditionProfile.EncoderPlan profile = HlsRenditionProfile.Plan(rendition.Rendition);
                tracks.Add(CreateVideoEncoder(plan.VideoStreamIndex, profile, interval));
                audioBitRate = profile.AudioBitRate;
            }

            if (plan.Audio is { } audio)
            {
                tracks.Add(CreateAudioTrack(audio.StreamIndex, audio.Format, audioBitRate, interval));
            }

            using HlsSegmentBuffer output = new();
            await using MediaProcessingSession session = await Engine.OpenProcessingAsync(input.Container, tracks,
                input.Allocator, new MediaProcessingOptions { Selection = interval }, cancellationToken);
            await using IContainerWriter writer = Engine.CreateContainerWriter("mpegts", output, session.Streams, input.Allocator);
            await session.WriteAsync(writer, cancellationToken);
            return output.ToArray();
        }

        private static MediaTrackRequest CreateAudioTrack(int streamIndex, AudioFormat? format, int bitRate, MediaTimeRange interval)
        {
            if (format is null)
            {
                return new PacketCopyRequest(streamIndex, 1, PacketCopyAlignment.PresentationStarts);
            }
            AacEncoderFactory encoder = new(new AacEncoderOptions { BitRate = bitRate });
            return new AudioEncodingRequest(streamIndex, 1, encoder, channels: 2, packetSelection: interval)
            {
                GapFill = new AudioGapFillOptions(format),
            };
        }

        private static VideoEncodingRequest CreateVideoEncoder(int streamIndex, HlsRenditionProfile.EncoderPlan profile, MediaTimeRange interval)
        {
            H264EncoderFactory encoder = new(new H264EncoderOptions
            {
                Quantizer = profile.Quantizer,
                EntropyCoding = H264EntropyCoding.Cabac,
            });
            return new VideoEncodingRequest(streamIndex, 0, encoder, new VideoPreparationOptions
            {
                MaximumWidth = profile.MaximumWidth,
                MaximumHeight = profile.MaximumHeight,
                OutputPixelFormat = VideoPixelFormat.Yuv420P8,
                RgbConversion = new(),
            }, outputTimeBase: interval.Start.TimeBase, intervalAlignment: VideoIntervalAlignment.CompleteFrames)
            {
                OverlapPreparation = Environment.ProcessorCount > 1,
            };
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
