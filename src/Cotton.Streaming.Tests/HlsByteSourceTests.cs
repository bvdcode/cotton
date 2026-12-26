// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Previews.Tests.TestInfrastructure;
using Mediana;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cotton.Streaming.Tests
{
    public class HlsByteSourceTests
    {
        [Test]
        public async Task InputFailure_WithInvalidDataException_DoesNotRejectTheVideo()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv");
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            CancellationToken ct = TestContext.CurrentContext.CancellationToken;
            InvalidDataException failure = new("Storage read failed.");
            HlsSource source = new(Guid.NewGuid(), () => new FailingReadStream(failure), null);

            InvalidDataException? error = await Assert.ThrowsAsync<InvalidDataException>(() => playback.GetPlanAsync(source, ct));
            Assert.That(error, Is.SameAs(failure));
            Assert.That(HlsPlayback.IsUnsupportedMedia(failure), Is.False);

            HlsSource restored = source with { OpenRead = () => File.OpenRead(path) };
            HlsVideoPlan plan = await playback.GetPlanAsync(restored, ct);
            Assert.That(plan.SegmentCount, Is.Positive);
        }

        [Test]
        public async Task Playback_ReusesReadAheadAcrossRequestsWithoutSynchronousReads()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv");
            List<ReadTrackingStream> streams = [];
            Stream Open()
            {
                ReadTrackingStream stream = new(File.OpenRead(path));
                streams.Add(stream);
                return stream;
            }

            CancellationToken ct = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            HlsSource source = new(Guid.NewGuid(), Open, null);
            HlsVideoPlan plan = await playback.GetPlanAsync(source, ct);
            HlsRenditionPlan original = plan.ResolveRendition("original")!;
            await playback.GetSegmentAsync(source, plan, original, 1, ct);
            Assert.That(streams, Has.Count.EqualTo(2));
            Assert.That(streams.Sum(s => s.SynchronousBytesRead), Is.Zero);
            Assert.That(streams[1].BytesRead, Is.Zero);
            Assert.That(streams.All(s => !s.CanRead), Is.True);
        }

        [Test]
        public async Task AttachFailure_ReleasesStreamAndDiscardsTheSession()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-h264.avi");
            CancellationToken ct = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            HlsSource source = new(Guid.NewGuid(), () => File.OpenRead(path), null);
            HlsVideoPlan plan = await playback.GetPlanAsync(source, ct);
            HlsRenditionPlan original = plan.Renditions.Single();
            using MemoryStream truncated = new();
            HlsSource invalid = source with { OpenRead = () => truncated };
            await Assert.ThrowsAsync<ArgumentException>(() => playback.GetSegmentAsync(invalid, plan, original, 0, ct));
            Assert.That(truncated.CanRead, Is.False);
            Assert.That(await playback.GetSegmentAsync(source, plan, original, 0, ct), Is.Not.Empty);
        }

        [Test]
        public async Task OutputLimit_IsEnforcedDuringEncoding()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-mjpeg.avi");
            CancellationToken ct = TestContext.CurrentContext.CancellationToken;
            MediaHlsOptions options = HlsRenditionProfile.Options(HlsRendition.Low) with { MaximumSegmentBytes = 4096 };
            await using FileStream input = File.OpenRead(path);
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(input, options, ct);
            using MemoryStream output = new();
            await Assert.ThrowsAsync<InvalidDataException>(async () => await session.WriteSegmentAsync(0, output, ct));
            Assert.That(output.Length, Is.LessThanOrEqualTo(options.MaximumSegmentBytes));
        }
    }
}
