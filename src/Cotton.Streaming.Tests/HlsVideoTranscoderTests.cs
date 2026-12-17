// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Media;
using Cotton.Previews.Tests.TestInfrastructure;
using Mediana;
using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;
using Mediana.Streaming.Hls;

namespace Cotton.Streaming.Tests
{
    public class HlsVideoTranscoderTests
    {
        [Test]
        public async Task Original_CopiesH264AtASeekBoundaryAndKeepsCompatibleAudio()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            VideoTranscoder transcoder = new();
            using ReadTrackingStream videoFile = new(File.OpenRead(path));
            await using HlsIndexedInput input = await transcoder.OpenInputAsync(new HlsByteSource(videoFile), token);
            long indexReads = videoFile.BytesRead;
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
            Assert.That(videoFile.BytesRead - indexReads, Is.LessThan(videoFile.Length));
            HlsRenditionPlan rendition = plan.Renditions.Single();
            Assert.That(rendition.Rendition, Is.EqualTo(HlsRendition.Original));
            Assert.That(plan.Audio is { Format: null }, Is.True);
            byte[] segment = await transcoder.TranscodeSegmentAsync(input, plan, rendition, 1, token);

            MediaEngine engine = MediaDecoderRegistry.CreateBuilder().AddContainer(new MpegTsReaderFactory()).Build();
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using RandomAccessStreamByteSource output = new(new MemoryStream(segment, writable: false));
            await using VideoSession original = await engine.OpenVideoAsync(source, cancellationToken: token);
            await using VideoSession remux = await engine.OpenVideoAsync(output, cancellationToken: token);
            int compared = 0;
            while (await original.ReadFrameAsync(token) is VideoFrame frame)
            {
                using (frame)
                {
                    if (frame.Timestamp!.Value.CompareTo(rendition.Segments[1].Start) < 0)
                    {
                        continue;
                    }
                    using VideoFrame? copy = await remux.ReadFrameAsync(token);
                    Assert.That(copy, Is.Not.Null);
                    for (int plane = 0; plane < frame.Planes.Count; plane++)
                    {
                        for (int row = 0; row < frame.Planes[plane].Height; row++)
                        {
                            Assert.That(frame.GetRow(plane, row).SequenceEqual(copy!.GetRow(plane, row)), Is.True);
                        }
                    }
                    compared++;
                }
            }
            Assert.That(compared, Is.EqualTo(32));
            Assert.That(await remux.ReadFrameAsync(token), Is.Null);
        }

        [Test]
        public async Task Original_IsNotOfferedWhenALaterSyncPacketIsNotIdr()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            VideoTranscoder transcoder = new();
            await using HlsIndexedInput input = await transcoder.OpenInputAsync(new HlsByteSource(File.OpenRead(path)), token);
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
            HlsRenditionPlan original = plan.Renditions.Single();
            Assert.That(original.Segments.Count, Is.GreaterThan(1));

            IIndexedPacketTimingReader container = ((HlsPacketInput)input).Container;
            EncodedStreamInfo video = container.Streams.Single(track => track.Kind == MediaKind.Video);
            await using HlsTestPacketReader reader = new(container, (IIndexedPacketRangeReader)container) { ReplaceLaterKeyFrames = true };
            HlsRenditionPlan? result = await HlsCopyPlan.TryCreateAsync(reader, video, plan.Audio, original.Segments, input.Allocator, token);

            Assert.That(reader.InspectedLaterPacket, Is.True);
            Assert.That(result, Is.Null);
        }

        [Test]
        public async Task Original_ChecksLaterCueSegmentsAndVerifiesProjectedOverruns()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-burst.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            await using HlsByteSource source = new(File.OpenRead(path));
            MediaBufferAllocator allocator = new(HlsSegmentBuffer.MaximumBytes);
            await using IContainerCueIndex cues = await MatroskaReader.OpenCueIndexAsync(source, allocator, 0, cancellationToken: token);
            HlsDeferredVodPlan schedule = await HlsVodPlanner.CreateDeferredAsync(cues, allocator, new()
            {
                VideoMode = HlsTrackMode.Copy,
                Planning = new() { TargetDuration = VideoTranscoder.TargetDuration },
            }, token);
            long first = (await schedule.EstimateSizeAsync(0, token)).MaximumBytes!.Value;
            long second = (await schedule.EstimateSizeAsync(1, token)).MaximumBytes!.Value;
            Assert.That(second, Is.GreaterThan(first));
            Assert.That(schedule.EstimateSizeFromCues(1).MayExceed(second), Is.True);

            HlsSegmentSizeCheck problem = await schedule.CheckSegmentSizesAsync(second - 1, cancellationToken: token);
            Assert.That(problem.Status, Is.EqualTo(HlsSegmentSizeStatus.BoundExceedsLimit));
            Assert.That(problem.SegmentNumber, Is.EqualTo(1));
            Assert.That((await schedule.CheckSegmentSizesAsync(second, cancellationToken: token)).GuaranteesFit, Is.True);
        }

        [Test]
        public async Task Original_AdvertisesPeakAndAverageTransportRatesFromCues()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-burst.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            VideoTranscoder transcoder = new();
            await using HlsIndexedInput input = await transcoder.OpenInputAsync(new HlsByteSource(File.OpenRead(path)), token, preferCues: true);
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
            string master = plan.BuildMasterPlaylist(quality => $"{quality}.m3u8");

            await using HlsByteSource source = new(File.OpenRead(path));
            MediaBufferAllocator allocator = new(HlsSegmentBuffer.MaximumBytes);
            await using IContainerCueIndex cues = await MatroskaReader.OpenCueIndexAsync(source, allocator, 0, cancellationToken: token);
            HlsDeferredVodPlan schedule = await HlsVodPlanner.CreateDeferredAsync(cues, allocator, new()
            {
                VideoMode = HlsTrackMode.Copy,
                Planning = new() { TargetDuration = VideoTranscoder.TargetDuration },
            }, token);
            await schedule.CheckSegmentSizesAsync(HlsSegmentBuffer.MaximumBytes, cancellationToken: token);
            HlsVodBandwidth rates = schedule.CalculateBandwidth(token);
            Assert.That(rates.Peak, Is.GreaterThan(rates.Average));
            Assert.That(master, Does.Contain($"#EXT-X-STREAM-INF:BANDWIDTH={rates.Peak},AVERAGE-BANDWIDTH={rates.Average},"));
        }

        private const int NearLimit = (int)(HlsSegmentBuffer.MaximumBytes * 184L / 188) - 256 * 1024;

        [TestCase("hls-avc-aac.mkv", 65 * 1024 * 1024, false, false)]
        [TestCase("hls-avc-aac.mkv", 63 * 1024 * 1024, false, false)]
        [TestCase("hls-avc-aac.mkv", null, false, false)]
        [TestCase("hls-avc-aac.mkv", NearLimit, false, true)]
        [TestCase("hls-avc-aac.mkv", NearLimit, true, false)]
        [TestCase("hls-h264.avi", 54 * 1024 * 1024, false, false)]
        public async Task Original_RequiresEverySegmentToFitAfterTransportFraming(string filename,
            int? lastPacketBytes, bool largerAudio, bool expectOriginal)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", filename);
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            VideoTranscoder transcoder = new();
            await using HlsIndexedInput input = await transcoder.OpenInputAsync(new HlsByteSource(File.OpenRead(path)), token);
            IIndexedPacketTimingReader container = ((HlsPacketInput)input).Container;
            int video = container.Streams.Single(track => track.Kind == MediaKind.Video).StreamIndex;
            long count = container.GetPacketCount(video);
            await using HlsTestPacketReader reader = new(container, (IIndexedPacketRangeReader)container)
            {
                Info = new ContainerInfo(container.Info.FormatId, streamInfo:
                    [new ContainerStreamInfo(video, packetIndex: new(count, HlsSegmentBuffer.MaximumBytes + 1024))]),
            };
            reader.Sizes[(video, count - 1)] = lastPacketBytes;
            if (largerAudio)
            {
                int audio = container.Streams.Single(track => track.Kind == MediaKind.Audio).StreamIndex;
                for (long i = 0; i < reader.GetPacketCount(audio); i++)
                {
                    reader.Sizes[(audio, i)] = 1400;
                }
            }

            HlsVideoPlan plan = await VideoTranscoder.PlanPacketsAsync(reader, input.Allocator, token);
            Assert.That(plan.ResolveRendition("original") is not null, Is.EqualTo(expectOriginal));
            Assert.That(plan.ResolveRendition("high") is not null, Is.EqualTo(!expectOriginal));
        }

        [TestCase("hls-avc-mp2.mkv", false)]
        [TestCase("hls-avc-mp2-44100.mkv", false)]
        [TestCase("hls-avc-mp2.mkv", true)]
        [TestCase("hls-avc-mp2-44100.mkv", true)]
        public async Task Original_CopiesVideoAndConvertsMp2ToAacThroughLastPacket(string filename, bool preferCues)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", filename);
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            VideoTranscoder transcoder = new();
            await using HlsIndexedInput input = await transcoder.OpenInputAsync(new HlsByteSource(File.OpenRead(path)), token, preferCues);
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
            HlsRenditionPlan rendition = plan.Renditions.Single();
            Assert.That(rendition.ResetTransport, Is.EqualTo(preferCues));
            Assert.That(rendition.Rendition, Is.EqualTo(HlsRendition.Original));
            Assert.That(plan.Audio is { Format: not null }, Is.True);

            byte[] segment = await transcoder.TranscodeSegmentAsync(input, plan, rendition, rendition.Segments.Count - 1, token);
            await using RandomAccessStreamByteSource output = new(new MemoryStream(segment, writable: false));
            await using IContainerReader container = await new MpegTsReaderFactory().OpenAsync(output, input.Allocator, token);
            Assert.That(container.Streams.Single(track => track.Kind == MediaKind.Audio).CodecId, Is.EqualTo("aac"));
        }

        [Test]
        public async Task MatroskaWithoutCopyableVideo_UsesPacketIndexForEncoding()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "video-1.webm");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            VideoTranscoder transcoder = new();
            await using HlsIndexedInput input = await transcoder.OpenInputAsync(
                new HlsByteSource(File.OpenRead(path)), token, preferCues: true);
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
            Assert.That(input, Is.TypeOf<HlsPacketInput>());
            Assert.That(plan.ResolveRendition("original"), Is.Null);
            byte[] segment = await transcoder.TranscodeSegmentAsync(input, plan, plan.ResolveRendition("low")!, 0, token);
            Assert.That(segment, Is.Not.Empty);
        }

        [Test]
        public async Task AdjacentSegments_ContinueDecodingAcrossStreams_AndSeekRestartsAtKeyFrame()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-long-gop.avi");
            VideoTranscoder transcoder = new();
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            await using HlsIndexedInput input = await transcoder.OpenInputAsync(new HlsByteSource(File.OpenRead(path)), token);
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
            HlsRenditionPlan rendition = plan.ResolveRendition("low")!;
            byte[] first = await transcoder.TranscodeSegmentAsync(input, plan, rendition, 0, token);

            await input.DetachAsync();
            ReadTrackingStream adjacent = new(File.OpenRead(path));
            input.Attach(adjacent);
            byte[] second = await transcoder.TranscodeSegmentAsync(input, plan, rendition, 1, token);
            await input.DetachAsync();

            ReadTrackingStream seek = new(File.OpenRead(path));
            input.Attach(seek);
            byte[] restarted = await transcoder.TranscodeSegmentAsync(input, plan, rendition, 1, token);
            Assert.That(adjacent.BytesRead, Is.LessThan(seek.BytesRead));
            Assert.That(restarted, Is.EqualTo(second));
            byte[] rewind = await transcoder.TranscodeSegmentAsync(input, plan, rendition, 0, token);
            Assert.That(rewind, Is.EqualTo(first));
        }

        [TestCase("hls-h264.avi", "original", 0, 48)]
        [TestCase("hls-h264.avi", "original", 1, 48)]
        [TestCase("hls-h264.avi", "original", 2, 8)]
        [TestCase("hls-mjpeg.avi", "high", 0, 48)]
        [TestCase("hls-mjpeg.avi", "high", 1, 48)]
        public async Task Avi_ProducesIndependentSegments(string filename, string quality, int index, int expectedFrames)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", filename);
            VideoTranscoder transcoder = new();
            CancellationToken token = TestContext.CurrentContext.CancellationToken;

            await using HlsIndexedInput input = await transcoder.OpenInputAsync(
                new HlsByteSource(File.OpenRead(path)), token);
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
            HlsRenditionPlan rendition = plan.ResolveRendition(quality)!;
            Assert.That(rendition, Is.Not.Null);
            Assert.That(rendition.Segments, Has.Count.EqualTo(3));
            MediaTimeRange interval = rendition.Segments[index];
            TimeBase seconds = new(1, 1);
            Assert.That(interval.Start, Is.EqualTo(new MediaTimestamp(index * 6, seconds)));
            Assert.That(interval.End, Is.EqualTo(new MediaTimestamp(Math.Min((index + 1) * 6, 13), seconds)));

            byte[] segment = await transcoder.TranscodeSegmentAsync(input, plan, rendition, index, token);
            await using RandomAccessStreamByteSource output = new(new MemoryStream(segment, writable: false));
            MediaEngine engine = MediaDecoderRegistry.CreateBuilder()
                .AddContainer(new MpegTsReaderFactory()).Build();
            await using VideoSession video = await engine.OpenVideoAsync(output, cancellationToken: token);

            int frames = 0;
            while (await video.ReadFrameAsync(token) is VideoFrame frame)
            {
                frame.Dispose();
                frames++;
            }

            Assert.That(frames, Is.EqualTo(expectedFrames));
        }
    }
}
