// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana;
using Mediana.Containers;
using Mediana.Containers.Avi;
using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.IO;
using Mediana.Streaming.Hls;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cotton.Streaming.Tests
{
    public class HlsCopyPlanTests
    {
        [Test]
        public async Task Original_DoesNotCutAtALaterSyncPacketThatIsNotIdr()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            MediaBufferAllocator allocator = new(HlsRenditionProfile.SegmentSizeLimit);
            MatroskaReaderFactory factory = new();
            await using IContainerReader input = await factory.OpenAsync(source, allocator, token);
            IIndexedPacketTimingReader container = (IIndexedPacketTimingReader)input;
            HlsVodOptions options = new() { VideoMode = HlsTrackMode.Copy };
            HlsVodPlan original = await HlsVodPlanner.CreateAsync(container, allocator, options, token);
            Assert.That(original.SegmentCount, Is.GreaterThan(1));
            await using HlsTestPacketReader reader = new(container, (IIndexedPacketRangeReader)container) { ReplaceLaterKeyFrames = true };
            HlsVodPlan merged = await HlsVodPlanner.CreateAsync(reader, allocator, options, token);

            Assert.That(reader.InspectedLaterPacket, Is.True);
            Assert.That(merged.SegmentCount, Is.EqualTo(1));
            Assert.That(merged.Segments[0].Video.End, Is.EqualTo(original.Segments[^1].Video.End));
        }

        [Test]
        public async Task Original_ChecksLaterCueSegmentsAndVerifiesProjectedOverruns()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-burst.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            MediaBufferAllocator allocator = new(HlsRenditionProfile.SegmentSizeLimit);
            await using IContainerCueIndex cues = await MatroskaReader.OpenCueIndexAsync(source, allocator, 0, cancellationToken: token);
            HlsDeferredVodPlan schedule = await HlsVodPlanner.CreateDeferredAsync(cues, allocator, new()
            {
                VideoMode = HlsTrackMode.Copy,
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
        public async Task Original_AdvertisesPeakAndAverageTransportRates()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-burst.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            HlsSource source = new(Guid.NewGuid(), () => File.OpenRead(path), null);
            HlsVideoPlan plan = await playback.GetPlanAsync(source, token);
            string master = plan.BuildMasterPlaylist(quality => $"{quality}.m3u8");

            await using FileStream file = File.OpenRead(path);
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(file,
                HlsRenditionProfile.Options(HlsRendition.Original), token);
            HlsVodBandwidth rates = session.Plan.CalculateBandwidth(token);
            Assert.That(rates.Peak, Is.GreaterThan(rates.Average));
            Assert.That(master, Does.Contain($"#EXT-X-STREAM-INF:BANDWIDTH={rates.Peak},AVERAGE-BANDWIDTH={rates.Average},"));
        }

        private const int NearLimit = (int)(HlsRenditionProfile.SegmentSizeLimit * 184L / 188) - 256 * 1024;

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
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            MediaBufferAllocator allocator = new(HlsRenditionProfile.SegmentSizeLimit);
            IContainerReaderFactory factory = Path.GetExtension(filename) switch
            {
                ".avi" => new AviReaderFactory(new() { ValidationMode = MediaValidationMode.Compatible }),
                ".mkv" => new MatroskaReaderFactory(),
                _ => throw new ArgumentException("Unsupported fixture container.", nameof(filename)),
            };
            await using IContainerReader input = await factory.OpenAsync(source, allocator, token);
            IIndexedPacketTimingReader container = (IIndexedPacketTimingReader)input;
            int video = container.Streams.Single(track => track.Kind == MediaKind.Video).StreamIndex;
            long count = container.GetPacketCount(video);
            await using HlsTestPacketReader reader = new(container, (IIndexedPacketRangeReader)container)
            {
                Info = new ContainerInfo(container.Info.FormatId, streamInfo:
                    [new ContainerStreamInfo(video, packetIndex: new(count, HlsRenditionProfile.SegmentSizeLimit + 1024))]),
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

            HlsVodOptions options = new()
            {
                VideoMode = HlsTrackMode.Copy,
                VideoStreamIndex = video,
                AudioStreamIndex = container.Streams.FirstOrDefault(track => track.Kind == MediaKind.Audio)?.StreamIndex,
                Transport = new() { MaximumOutputBytes = HlsRenditionProfile.SegmentSizeLimit },
            };
            if (expectedCopySegments is null)
            {
                await Assert.ThrowsAsync<NotSupportedException>(async () =>
                    await HlsVodPlanner.CreateAsync(reader, allocator, options, token));
                return;
            }
            HlsVodPlan plan = await HlsVodPlanner.CreateAsync(reader, allocator, options, token);
            Assert.That(plan.CopiesVideo, Is.True);
            Assert.That(plan.SegmentCount, Is.EqualTo(expectedCopySegments));
        }
    }
}
