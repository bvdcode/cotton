// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Previews;
using Mediana;
using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Containers.Matroska;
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
    public class VideoTranscoder(ILogger<VideoTranscoder>? logger = null)
    {
        public const string SegmentContentType = "video/mp2t";

        private const int BufferBudgetBytes = 256 * 1024 * 1024;
        internal static readonly MediaDuration TargetDuration = new(HlsManifestBuilder.SegmentDurationSeconds, new TimeBase(1, 1));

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

        internal async Task<HlsIndexedInput> OpenInputAsync(HlsByteSource source, CancellationToken cancellationToken,
            bool preferCues = false)
        {
            MediaBufferAllocator allocator = new(BufferBudgetBytes);
            HlsIndexedInput? input = null;
            try
            {
                IContainerReaderFactory reader = await MediaDecoderRegistry.IdentifyContainerAsync(source, cancellationToken);
                if (preferCues && reader is MatroskaReaderFactory)
                {
                    input = await HlsCueInput.TryOpenAsync(source, allocator, Engine, logger, cancellationToken);
                    if (input is not null)
                    {
                        return input;
                    }
                }

                HlsContainerFactory factory = new(reader);
                MediaEngine opener = new MediaEngineBuilder().AddContainer(factory).Build();
                ContainerSession session = await opener.OpenContainerAsync(source, allocator, new MediaOpenOptions(), cancellationToken);
                input = new HlsPacketInput(source, session, factory.Index!, allocator);
                return input;
            }
            finally
            {
                if (input is null)
                {
                    await source.DisposeAsync();
                }
            }
        }

        internal Task<HlsVideoPlan> PlanAsync(HlsIndexedInput input, CancellationToken cancellationToken,
            IReadOnlyDictionary<string, string>? metadata = null) =>
            input switch
            {
                HlsCueInput cues => Task.FromResult(cues.Plan),
                HlsPacketInput packets => PlanPacketsAsync(packets.Container, input.Allocator, cancellationToken, metadata),
                _ => throw new ArgumentOutOfRangeException(nameof(input)),
            };

        internal static async Task<HlsVideoPlan> PlanPacketsAsync(IIndexedPacketTimingReader container,
            MediaBufferAllocator allocator, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? metadata = null)
        {
            EncodedStreamInfo video = container.Streams.FirstOrDefault(stream => stream.Kind == MediaKind.Video)
                ?? throw new NotSupportedException("The container has no video track.");
            using VideoSegmentPlan segments = VideoSegmentPlanner.Create(container, video.StreamIndex, TargetDuration, allocator, cancellationToken);
            if (segments.Count == 0)
            {
                throw new InvalidDataException("The video track contains no playable segments.");
            }

            (int StreamIndex, AudioFormat? Format)? audio = await PlanAudioAsync(container, allocator, cancellationToken);
            HlsRenditionPlan? original = await HlsCopyPlan.TryCreateAsync(
                container, video, audio, segments, allocator, cancellationToken);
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
            IIndexedPacketTimingReader container, MediaBufferAllocator allocator, CancellationToken cancellationToken)
        {
            EncodedStreamInfo? audio = container.Streams.FirstOrDefault(stream => stream.Kind == MediaKind.Audio);
            if (audio is null || container.GetPacketCount(audio.StreamIndex) == 0)
            {
                return null;
            }
            if (HlsCopyPlan.CanCopyAudio(container, audio))
            {
                return (audio.StreamIndex, null);
            }

            await using AudioSession session = Engine.OpenAudio(new BorrowedContainerReader(container), allocator,
                audio.StreamIndex, cancellationToken: cancellationToken);
            using AudioFrame first = await session.ReadFrameAsync(cancellationToken)
                ?? throw new InvalidDataException("The audio track contains no decoded samples.");
            return (audio.StreamIndex, first.Format);
        }

        internal async Task<byte[]> TranscodeSegmentAsync(
            HlsIndexedInput input, HlsVideoPlan plan, HlsRenditionPlan rendition, int segmentIndex, CancellationToken cancellationToken)
        {
            input.Source.BeginStreaming();
            MediaTimeRange interval = rendition.Segments[segmentIndex];
            if (input is HlsCueInput cues)
            {
                IReadOnlyList<MediaTimeRange> windows = cues.Plan.Renditions[0].Segments;
                if (!rendition.ResetTransport || windows.Count != rendition.Segments.Count || windows[segmentIndex] != interval)
                {
                    throw new InvalidDataException("The video cue schedule has changed.");
                }
                return await cues.WriteSegmentAsync(segmentIndex, cancellationToken);
            }
            if (input is not HlsPacketInput packets || rendition.ResetTransport)
            {
                throw new InvalidDataException("The video packet index does not match the playlist.");
            }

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
            await Engine.ProcessIndexedAsync(packets.Session, output, "mpegts", tracks, input.Allocator,
                new MediaProcessingOptions { Selection = interval }, cancellationToken);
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
