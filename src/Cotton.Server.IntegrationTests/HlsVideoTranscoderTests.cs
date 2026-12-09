// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Previews;
using Cotton.Server.Services;
using Mediana;
using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Cotton.Server.IntegrationTests
{
    public class HlsVideoTranscoderTests
    {
        [Test]
        public async Task Original_CopiesH264AtASeekBoundaryAndKeepsCompatibleAudio()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            VideoTranscoder transcoder = new();
            await using HlsIndexedInput input = await transcoder.OpenInputAsync(new HlsByteSource(File.OpenRead(path)), token);
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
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
            HlsRenditionPlan original = (await transcoder.PlanAsync(input, token)).Renditions.Single();
            Assert.That(original.Segments.Count, Is.GreaterThan(1));

            IIndexedPacketTimingReader container = input.Container;
            EncodedStreamInfo video = container.Streams.Single(track => track.Kind == MediaKind.Video);
            await using HlsMisflaggedSyncPacketReader reader = new(container, (IIndexedPacketRangeReader)container);
            HlsRenditionPlan? result = await HlsCopyPlan.TryCreateAsync(reader, video, original.Segments, input.Allocator, token);

            Assert.That(reader.InspectedLaterPacket, Is.True);
            Assert.That(result, Is.Null);
        }

        [TestCase(0)]
        [TestCase(1)]
        public async Task H264InAvi_TranscodesAnIndependentSegment(int index)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-h264.avi");
            VideoTranscoder transcoder = new();
            CancellationToken token = TestContext.CurrentContext.CancellationToken;

            await using HlsIndexedInput input = await transcoder.OpenInputAsync(
                new HlsByteSource(File.OpenRead(path)), token);
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
            Assert.That(plan.ResolveRendition("original"), Is.Null);
            HlsRenditionPlan rendition = plan.ResolveRendition("high")!;
            Assert.That(rendition.Segments, Has.Count.EqualTo(3));
            MediaTimeRange interval = rendition.Segments[index];
            TimeBase seconds = new(1, 1);
            Assert.That(interval.Start, Is.EqualTo(new MediaTimestamp(index * 6, seconds)));
            Assert.That(interval.End, Is.EqualTo(new MediaTimestamp((index + 1) * 6, seconds)));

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

            Assert.That(frames, Is.EqualTo(48));
        }
    }
}
