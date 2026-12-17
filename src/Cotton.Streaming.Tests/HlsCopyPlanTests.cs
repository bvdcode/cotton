// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Media;
using Mediana;
using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Streaming.Hls;

namespace Cotton.Streaming.Tests
{
    public class HlsCopyPlanTests
    {
        [Test]
        public async Task Original_DoesNotCutAtALaterSyncPacketThatIsNotIdr()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            VideoTranscoder transcoder = new();
            await using HlsIndexedInput input = await transcoder.OpenInputAsync(new HlsByteSource(File.OpenRead(path)), token);
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
            HlsRenditionPlan original = plan.Renditions.Single();
            Assert.That(original.Segments.Count, Is.GreaterThan(1));

            IIndexedPacketTimingReader container = ((HlsPacketInput)input).Container;
            await using HlsTestPacketReader reader = new(container, (IIndexedPacketRangeReader)container) { ReplaceLaterKeyFrames = true };
            HlsCopyPlan? result = await HlsCopyPlan.TryCreateAsync(reader, MediaDecoderRegistry.CreateBuilder().Build(), input.Allocator, null, token);

            Assert.That(reader.InspectedLaterPacket, Is.True);
            Assert.That(result, Is.Not.Null);
            HlsRenditionPlan merged = result!.Plan.Renditions.Single();
            Assert.That(merged.Segments, Is.EqualTo(new[] { new MediaTimeRange(original.Segments[0].Start, original.Segments[^1].End) }));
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

        [TestCase(false)]
        [TestCase(true)]
        public async Task Original_AdvertisesPeakAndAverageTransportRates(bool preferCues)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-burst.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            VideoTranscoder transcoder = new();
            await using HlsIndexedInput input = await transcoder.OpenInputAsync(new HlsByteSource(File.OpenRead(path)), token, preferCues);
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
            string master = plan.BuildMasterPlaylist(quality => $"{quality}.m3u8");

            HlsVodBandwidth rates = await ReferenceRatesAsync(path, preferCues, token);
            Assert.That(rates.Peak, Is.GreaterThan(rates.Average));
            Assert.That(master, Does.Contain($"#EXT-X-STREAM-INF:BANDWIDTH={rates.Peak},AVERAGE-BANDWIDTH={rates.Average},"));
        }

        private static async Task<HlsVodBandwidth> ReferenceRatesAsync(string path, bool preferCues, CancellationToken token)
        {
            await using HlsByteSource source = new(File.OpenRead(path));
            MediaBufferAllocator allocator = new(HlsSegmentBuffer.MaximumBytes);
            HlsVodOptions options = new() { VideoMode = HlsTrackMode.Copy, Planning = new() { TargetDuration = VideoTranscoder.TargetDuration } };
            if (preferCues)
            {
                await using IContainerCueIndex cues = await MatroskaReader.OpenCueIndexAsync(source, allocator, 0, cancellationToken: token);
                HlsDeferredVodPlan deferred = await HlsVodPlanner.CreateDeferredAsync(cues, allocator, options, token);
                await deferred.CheckSegmentSizesAsync(HlsSegmentBuffer.MaximumBytes, cancellationToken: token);
                return deferred.CalculateBandwidth(token);
            }

            await using IContainerReader reader = await new MatroskaReaderFactory().OpenAsync(source, allocator, token);
            HlsVodPlan schedule = await HlsVodPlanner.CreateAsync((IIndexedPacketTimingReader)reader, allocator, options, token);
            return schedule.CalculateBandwidth(token);
        }

        private const int NearLimit = (int)(HlsSegmentBuffer.MaximumBytes * 184L / 188) - 256 * 1024;

        [TestCase("hls-avc-aac.mkv", 65 * 1024 * 1024, null, null)]
        [TestCase("hls-avc-aac.mkv", 63 * 1024 * 1024, null, null)]
        [TestCase("hls-avc-aac.mkv", null, null, null)]
        [TestCase("hls-avc-aac.mkv", NearLimit, null, 2)]
        [TestCase("hls-avc-aac.mkv", NearLimit, 1400, 4)]
        [TestCase("hls-avc-aac.mkv", NearLimit, 3200, null)]
        [TestCase("hls-h264.avi", 54 * 1024 * 1024, null, null)]
        public async Task Original_RequiresEverySegmentToFitAfterTransportFraming(string filename,
            int? lastPacketBytes, int? audioPacketBytes, int? expectedCopySegments)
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
            if (audioPacketBytes.HasValue)
            {
                int audio = container.Streams.Single(track => track.Kind == MediaKind.Audio).StreamIndex;
                for (long i = 0; i < reader.GetPacketCount(audio); i++)
                {
                    reader.Sizes[(audio, i)] = audioPacketBytes;
                }
            }

            HlsPacketInput packets = new(input.Source, ((HlsPacketInput)input).Session, reader, input.Allocator);
            HlsVideoPlan plan = await transcoder.PlanAsync(packets, token);
            Assert.That(plan.ResolveRendition("original")?.SegmentCount, Is.EqualTo(expectedCopySegments));
            Assert.That(plan.ResolveRendition("high") is not null, Is.EqualTo(!expectedCopySegments.HasValue));
        }
    }
}
