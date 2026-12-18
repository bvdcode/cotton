// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Media;
using Cotton.Previews.Tests.TestInfrastructure;
using Mediana;
using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cotton.Streaming.Tests
{
    public class HlsVideoTranscoderTests
    {
        [Test]
        public async Task PlanningAgainWithDimensions_PreservesSingleAudioFrame()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-single-audio-frame.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            HlsSource input = new(Guid.NewGuid(), () => File.OpenRead(path), null);
            HlsVideoPlan plan = await playback.GetPlanAsync(input, token);
            Assert.That(plan.ResolveRendition("source"), Is.Null);
            HlsSource updated = input with { Dimensions = (64, 64) };
            HlsVideoPlan revised = await playback.GetPlanAsync(updated, token);
            byte[] bytes = await playback.GetSegmentAsync(updated, revised, revised.ResolveRendition("source")!, 0, token);
            await AssertAacAsync(bytes, token);
        }

        [Test]
        public async Task Original_CopiesH264AtASeekBoundaryAndKeepsCompatibleAudio()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            HlsSource input = new(Guid.NewGuid(), () => File.OpenRead(path), null);
            HlsVideoPlan plan = await playback.GetPlanAsync(input, token);
            HlsRenditionPlan rendition = plan.Renditions.Single();
            Assert.That(rendition.Rendition, Is.EqualTo(HlsRendition.Original));
            byte[] segment = await playback.GetSegmentAsync(input, plan, rendition, 1, token);
            await AssertAacAsync(segment, token);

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
                    if (frame.Timestamp!.Value.CompareTo(new MediaTimestamp(8, new TimeBase(1, 1))) < 0)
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

        [TestCase("hls-avc-mp2.mkv")]
        [TestCase("hls-avc-mp2-44100.mkv")]
        public async Task Original_CopiesVideoAndConvertsMp2ToAacThroughLastPacket(string filename)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", filename);
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            HlsSource input = new(Guid.NewGuid(), () => File.OpenRead(path), null);
            HlsVideoPlan plan = await playback.GetPlanAsync(input, token);
            HlsRenditionPlan rendition = plan.Renditions.Single();
            Assert.That(rendition.Rendition, Is.EqualTo(HlsRendition.Original));
            byte[] segment = await playback.GetSegmentAsync(input, plan, rendition, plan.SegmentCount - 1, token);
            await AssertAacAsync(segment, token);
        }

        private static async Task AssertAacAsync(byte[] segment, CancellationToken token)
        {
            await using RandomAccessStreamByteSource output = new(new MemoryStream(segment, writable: false));
            MediaBufferAllocator allocator = new(HlsRenditionProfile.SegmentSizeLimit);
            await using IContainerReader container = await new MpegTsReaderFactory().OpenAsync(output, allocator, token);
            Assert.That(container.Streams.Single(track => track.Kind == MediaKind.Audio).CodecId, Is.EqualTo("aac"));
        }

        [Test]
        public async Task MatroskaWithoutCopyableVideo_EncodesLowRendition()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "video-1.webm");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            HlsSource input = new(Guid.NewGuid(), () => File.OpenRead(path), null);
            HlsVideoPlan plan = await playback.GetPlanAsync(input, token);
            Assert.That(plan.ResolveRendition("original"), Is.Null);
            byte[] segment = await playback.GetSegmentAsync(input, plan, plan.ResolveRendition("low")!, 0, token);
            Assert.That(segment, Is.Not.Empty);
        }

        [Test]
        public async Task AdjacentSegments_AndSeekReuseCachedBytesAndProduceIdenticalFrames()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-long-gop.avi");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            await using FileStream file = File.OpenRead(path);
            MediaHlsOptions options = HlsRenditionProfile.Options(HlsRendition.Low);
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(file, options, token);
            using MemoryStream first = new();
            await session.WriteSegmentAsync(0, first, token);
            await session.DetachInputAsync();

            using ReadTrackingStream adjacent = new(File.OpenRead(path));
            session.AttachInput(adjacent);
            using MemoryStream second = new();
            await session.WriteSegmentAsync(1, second, token);
            await session.DetachInputAsync();

            using ReadTrackingStream seek = new(File.OpenRead(path));
            session.AttachInput(seek);
            using MemoryStream restarted = new();
            await session.WriteSegmentAsync(1, restarted, token);
            Assert.That(adjacent.BytesRead, Is.Zero);
            Assert.That(seek.BytesRead, Is.Zero);
            Assert.That(restarted.ToArray(), Is.EqualTo(second.ToArray()));
            using MemoryStream rewind = new();
            await session.WriteSegmentAsync(0, rewind, token);
            Assert.That(rewind.ToArray(), Is.EqualTo(first.ToArray()));
        }

        [TestCase("hls-h264.avi", "original", 0, 48)]
        [TestCase("hls-h264.avi", "original", 1, 48)]
        [TestCase("hls-h264.avi", "original", 2, 8)]
        [TestCase("hls-mjpeg.avi", "high", 0, 48)]
        [TestCase("hls-mjpeg.avi", "high", 1, 48)]
        public async Task Avi_ProducesIndependentSegments(string filename, string quality, int index, int expectedFrames)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", filename);
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            HlsSource input = new(Guid.NewGuid(), () => File.OpenRead(path), null);
            HlsVideoPlan plan = await playback.GetPlanAsync(input, token);
            HlsRenditionPlan rendition = plan.ResolveRendition(quality)!;
            Assert.That(rendition, Is.Not.Null);
            Assert.That(plan.SegmentCount, Is.EqualTo(3));
            byte[] segment = await playback.GetSegmentAsync(input, plan, rendition, index, token);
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
