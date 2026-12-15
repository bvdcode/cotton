// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Previews;
using Cotton.Previews.Tests.TestInfrastructure;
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

            IIndexedPacketTimingReader container = input.Container;
            EncodedStreamInfo video = container.Streams.Single(track => track.Kind == MediaKind.Video);
            await using HlsTestPacketReader reader = new(container, (IIndexedPacketRangeReader)container) { ReplaceLaterKeyFrames = true };
            HlsRenditionPlan? result = await HlsCopyPlan.TryCreateAsync(reader, video, plan.Audio, original.Segments, input.Allocator, token);

            Assert.That(reader.InspectedLaterPacket, Is.True);
            Assert.That(result, Is.Null);
        }

        private const int NearLimit = (int)(HlsSegmentBuffer.MaximumBytes * 184L / 188) - 256 * 1024;

        [TestCase(65 * 1024 * 1024, false, false)]
        [TestCase(63 * 1024 * 1024, false, false)]
        [TestCase(null, false, false)]
        [TestCase(NearLimit, false, true)]
        [TestCase(NearLimit, true, false)]
        public async Task Original_RequiresEverySegmentToFitAfterTransportFraming(int? lastPacketBytes,
            bool largerAudio, bool expectOriginal)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            VideoTranscoder transcoder = new();
            await using HlsIndexedInput input = await transcoder.OpenInputAsync(new HlsByteSource(File.OpenRead(path)), token);
            IIndexedPacketTimingReader container = input.Container;
            int video = container.Streams.Single(track => track.Kind == MediaKind.Video).StreamIndex;
            long count = container.GetPacketCount(video);
            HlsTestPacketReader reader = new(container, (IIndexedPacketRangeReader)container)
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
            await using HlsIndexedInput variable = new(new HlsByteSource(Stream.Null), reader, input.Allocator);

            HlsVideoPlan plan = await transcoder.PlanAsync(variable, token);
            Assert.That(plan.ResolveRendition("original") is not null, Is.EqualTo(expectOriginal));
            Assert.That(plan.ResolveRendition("high") is not null, Is.EqualTo(!expectOriginal));
        }

        [Test]
        public async Task Original_CopiesVideoAndConvertsMp2ToAac()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-mp2.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            VideoTranscoder transcoder = new();
            await using HlsIndexedInput input = await transcoder.OpenInputAsync(new HlsByteSource(File.OpenRead(path)), token);
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
            HlsRenditionPlan rendition = plan.Renditions.Single();
            Assert.That(rendition.Rendition, Is.EqualTo(HlsRendition.Original));
            Assert.That(plan.Audio is { Format: not null }, Is.True);

            byte[] segment = await transcoder.TranscodeSegmentAsync(input, plan, rendition, 0, token);
            await using RandomAccessStreamByteSource output = new(new MemoryStream(segment, writable: false));
            await using IContainerReader container = await new MpegTsReaderFactory().OpenAsync(output, input.Allocator, token);
            Assert.That(container.Streams.Single(track => track.Kind == MediaKind.Audio).CodecId, Is.EqualTo("aac"));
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
