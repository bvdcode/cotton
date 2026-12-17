// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Media;
using Mediana;
using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Streaming.Hls;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;

namespace Cotton.Streaming
{
    internal class HlsCueInput(HlsByteSource source, IContainerCueIndex index, MediaBufferAllocator allocator,
        HlsDeferredVodPlan schedule, HlsVideoPlan plan) : HlsIndexedInput(source, index, allocator)
    {
        public HlsVideoPlan Plan { get; } = plan;
        public override long SizeBytes => base.SizeBytes + (long)schedule.Windows.Count * Unsafe.SizeOf<HlsVideoWindow>();

        public async Task<byte[]> WriteSegmentAsync(int number, CancellationToken token)
        {
            using HlsSegmentBuffer output = new();
            await schedule.WriteSegmentAsync(number, output, token);
            return output.ToArray();
        }

        public static async Task<HlsCueInput?> TryOpenAsync(HlsByteSource source, MediaBufferAllocator allocator,
            MediaEngine engine, ILogger? logger, CancellationToken token)
        {
            IContainerCueIndex? cues = null;
            try
            {
                cues = await MatroskaReader.OpenCueIndexAsync(source, allocator, videoStreamIndex: 0, cancellationToken: token);
                if (!HlsCopyPlan.CanCopyVideo(cues.Streams[cues.VideoStreamIndex]))
                {
                    return null;
                }

                EncodedStreamInfo? audio = cues.Streams.FirstOrDefault(stream => stream.Kind == MediaKind.Audio);
                HlsAacEncoding? encoding = audio is not null && !HlsCopyPlan.CanCopyAudio(audio)
                    ? await PrepareAudioAsync(cues, audio, allocator, engine, token)
                    : null;
                HlsVodOptions options = new()
                {
                    VideoMode = HlsTrackMode.Copy,
                    VideoStreamIndex = cues.VideoStreamIndex,
                    AudioStreamIndex = audio?.StreamIndex,
                    AudioEncoding = encoding,
                    RequireAac = true,
                    Transport = new() { MaximumOutputBytes = HlsSegmentBuffer.MaximumBytes },
                    Planning = new() { TargetDuration = VideoTranscoder.TargetDuration },
                };
                HlsDeferredVodPlan schedule = HlsVodPlanner.CreateDeferred(cues, allocator, options, token);
                if (await GetPeakBandwidthAsync(schedule, HlsSegmentBuffer.MaximumBytes, token) is not int peak)
                {
                    return null;
                }

                MediaTimeRange[] windows = schedule.Windows.Select(w => new MediaTimeRange(w.Start, w.End)).ToArray();
                double seconds = HlsManifestBuilder.Seconds(new(windows[0].Start, windows[^1].End));
                int bandwidth = Math.Max(HlsCopyBudget.Bandwidth(source.Length!.Value, seconds), peak);
                HlsRenditionPlan original = new(HlsRendition.Original, "Original", bandwidth, windows, resetTransport: true);
                HlsVideoPlan plan = new(cues.VideoStreamIndex,
                    audio is null ? null : (audio.StreamIndex, encoding?.InputFormat), [original]);
                HlsCueInput result = new(source, cues, allocator, schedule, plan);
                cues = null;
                return result;
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
            {
                logger?.LogDebug(ex, "Matroska cues cannot be used for HLS copy. Planning from packet timings.");
                return null;
            }
            finally
            {
                if (cues is not null)
                {
                    await cues.DisposeAsync();
                }
            }
        }

        internal static async ValueTask<int?> GetPeakBandwidthAsync(HlsDeferredVodPlan schedule, long maximumBytes,
            CancellationToken token)
        {
            int peak = 0;
            foreach (HlsCueSizeEstimate estimate in schedule.EstimateSizesFromCues(token))
            {
                long? size = estimate.EstimatedMaximumBytes;
                if (estimate.Number == 0 || estimate.MayExceed(maximumBytes))
                {
                    MpegTsSizeEstimate verified = await schedule.EstimateSizeAsync(estimate.Number, token);
                    size = verified.MaximumBytes;
                }
                if (size is not long bytes || bytes > maximumBytes)
                {
                    return null;
                }

                HlsVideoWindow window = schedule.Windows[estimate.Number];
                double seconds = HlsManifestBuilder.Seconds(new(window.Start, window.End));
                peak = Math.Max(peak, HlsCopyBudget.Bandwidth(bytes, seconds));
            }
            return peak;
        }

        private static async Task<HlsAacEncoding> PrepareAudioAsync(IContainerCueIndex cues, EncodedStreamInfo audio,
            MediaBufferAllocator allocator, MediaEngine engine, CancellationToken token)
        {
            await using ContainerCueWindow window = await cues.OpenWindowAsync(0, 1, token);
            EncodedStreamInfo configured = window.Reader.Streams.Single(s => s.StreamIndex == audio.StreamIndex);
            IAudioDecoderFactory decoder = MediaDecoderRegistry.FindAudioDecoder(configured)
                ?? throw new NotSupportedException($"Unsupported audio codec '{audio.CodecId}'.");
            await using AudioSession session = engine.OpenAudio(new BorrowedContainerReader(window.Reader),
                allocator, audio.StreamIndex, cancellationToken: token);
            using AudioFrame first = await session.ReadFrameAsync(token)
                ?? throw new NotSupportedException("No audio samples in the first cue window.");
            MediaTimestamp start = first.Timestamp ?? throw new NotSupportedException("Missing audio timestamp.");
            TimeBase clock = new(1, first.Format.SampleRate);
            MediaTimeRange audible = new(start.Rescale(clock, TimestampRounding.NearestEven),
                cues.End.Rescale(clock, TimestampRounding.NearestEven));
            int bitRate = HlsRenditionProfile.Plan(HlsRendition.Source).AudioBitRate;
            return new HlsAacEncoding(audio.StreamIndex, decoder, first.Format, audible, new() { BitRate = bitRate }, 2)
            {
                FillGapsWithSilence = true,
            };
        }
    }
}
