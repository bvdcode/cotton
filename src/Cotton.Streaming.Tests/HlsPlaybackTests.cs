// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Previews;
using Mediana;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cotton.Streaming.Tests
{
    public class HlsPlaybackTests
    {
        [TestCase("mpeg2video.mkv", "low")]
        [TestCase("ffv1.mkv", "source")]
        public async Task MatroskaWithoutCover_ProducesPlayableSegment(string fixture, string quality)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture);
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            await using FileStream stream = File.OpenRead(path);
            MediaMetadataInfo metadata = await MediaMetadataReader.ReadAsync(stream, token);
            (int, int)? dimensions = metadata is { Width: int width, Height: int height } ? (width, height) : null;
            HlsSource source = new(Guid.NewGuid(), () => File.OpenRead(path), dimensions);
            HlsVideoPlan plan = await playback.GetPlanAsync(source, token);
            HlsRenditionPlan rendition = plan.Renditions.Single(item => item.Quality == quality);
            string playlist = plan.BuildMediaPlaylist(index => $"{index}.ts");
            Assert.That(playlist, Does.Contain("0.ts"));
            byte[] segment = await playback.GetSegmentAsync(source, plan, rendition, 0, token);
            Assert.That(segment, Is.Not.Empty);
            Assert.That(segment[0], Is.EqualTo(0x47));
        }

        [Test]
        public async Task CachedPlayback_ReopensOnlyForUncachedSegmentsAndReleasesEachStream()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv");
            List<Stream> opened = [];
            Stream OpenRead()
            {
                Stream stream = File.OpenRead(path);
                opened.Add(stream);
                return stream;
            }

            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(2, 2, new(), NullLoggerFactory.Instance);
            HlsSource source = new(Guid.NewGuid(), OpenRead, null);
            HlsVideoPlan plan = await playback.GetPlanAsync(source, token);
            HlsRenditionPlan original = plan.ResolveRendition("original")!;
            Assert.That(plan.BuildMasterPlaylist(quality => $"{quality}.m3u8"), Does.Contain("original.m3u8"));
            Assert.That(plan.BuildMediaPlaylist(index => $"{index}.ts"), Does.Contain("0.ts"));
            Assert.That(await playback.GetPlanAsync(source, token), Is.SameAs(plan));
            Assert.That(opened, Has.Count.EqualTo(1));
            Assert.That(opened[0].CanRead, Is.False);

            Task<byte[]> first = playback.GetSegmentAsync(source, plan, original, 0, token);
            Task<byte[]> second = playback.GetSegmentAsync(source, plan, original, 0, token);
            byte[][] segments = await Task.WhenAll(first, second);
            Assert.That(segments[0], Is.Not.Empty);
            Assert.That(segments[1], Is.SameAs(segments[0]));
            Assert.That(opened, Has.Count.EqualTo(2));
            Assert.That(opened[1].CanRead, Is.False);
        }

        [Test]
        public async Task SameFile_SharesContentButDoesNotShareRequestUrls()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(2, 2, new(), NullLoggerFactory.Instance);
            HlsSource source = new(Guid.NewGuid(), () => File.OpenRead(path), null);
            HlsVideoPlan plan = await playback.GetPlanAsync(source, token);
            string first = plan.BuildMediaPlaylist(i => $"{i}.ts?token=first");
            string second = plan.BuildMediaPlaylist(i => $"{i}.ts?token=second");
            Assert.That(first, Does.Contain("1.ts?token=first"));
            Assert.That(second, Does.Contain("1.ts?token=second").And.Not.Contain("first"));
            Assert.That(second, Does.Contain("#EXT-X-DISCONTINUITY"));
        }

        [Test]
        public async Task RenditionSwitch_DoesNotReuseTheOtherEncodersSegments()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-mjpeg.avi");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(2, 2, new(), NullLoggerFactory.Instance);
            HlsSource source = new(Guid.NewGuid(), () => File.OpenRead(path), (64, 48));
            HlsVideoPlan plan = await playback.GetPlanAsync(source, token);
            HlsRenditionPlan high = plan.ResolveRendition("high")!;
            HlsRenditionPlan low = plan.ResolveRendition("low")!;
            byte[] first = await playback.GetSegmentAsync(source, plan, high, 1, token);
            byte[] second = await playback.GetSegmentAsync(source, plan, low, 1, token);
            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(await playback.GetSegmentAsync(source, plan, high, 1, token), Is.SameAs(first));
        }

        [Test]
        public async Task EncodedPlaylists_UseTheMasterScheduleWithoutReopeningStorage()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-long-gop.avi");
            CancellationToken ct = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            int sourceOpens = 0;
            HlsSource source = new(Guid.NewGuid(), () =>
            {
                sourceOpens++;
                return File.OpenRead(path);
            }, (144, 96));
            HlsVideoPlan plan = await playback.GetPlanAsync(source, ct);
            Assert.That(plan.Renditions, Has.Count.EqualTo(4));
            Assert.That(plan.SegmentCount, Is.GreaterThan(1));

            foreach (HlsRenditionPlan rendition in plan.Renditions)
            {
                string SegmentUrl(int i) => $"{i}.ts?quality={rendition.Quality}";
                await using FileStream stream = File.OpenRead(path);
                await using MediaHlsSession session = await MediaFile.OpenHlsAsync(stream, rendition.Options, ct);
                Assert.That(plan.BuildMediaPlaylist(SegmentUrl), Is.EqualTo(session.CreateMediaPlaylist(SegmentUrl)));
            }

            Assert.That(sourceOpens, Is.EqualTo(1));
        }

        [Test]
        public async Task CancelledSegment_CanBeRequestedAgain()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-h264.avi");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            HlsSource source = new(Guid.NewGuid(), () => File.OpenRead(path), null);
            HlsVideoPlan plan = await playback.GetPlanAsync(source, token);
            HlsRenditionPlan original = plan.Renditions.Single();
            using CancellationTokenSource cancelled = new();
            HlsSource interrupted = source with
            {
                OpenRead = () =>
                {
                    cancelled.Cancel();
                    return File.OpenRead(path);
                },
            };
            await Assert.CatchAsync<OperationCanceledException>(() =>
                playback.GetSegmentAsync(interrupted, plan, original, 1, cancelled.Token));
            Assert.That(await playback.GetSegmentAsync(source, plan, original, 1, token), Is.Not.Empty);
        }

        [TestCase("source")]
        [TestCase("high")]
        [TestCase("med")]
        [TestCase("low")]
        public async Task EncodedRendition_PlaylistMatchesAddressableSegments(string quality)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-mjpeg.avi");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            HlsSource source = new(Guid.NewGuid(), () => File.OpenRead(path), (64, 48));
            HlsVideoPlan plan = await playback.GetPlanAsync(source, token);
            HlsRenditionPlan rendition = plan.ResolveRendition(quality)!;
            string playlist = plan.BuildMediaPlaylist(i => $"{i}.ts");
            Assert.That(playlist.Split('\n').Count(line => line.EndsWith(".ts", StringComparison.Ordinal)),
                Is.EqualTo(plan.SegmentCount));
            Assert.That(await playback.GetSegmentAsync(source, plan, rendition, plan.SegmentCount - 1, token), Is.Not.Empty);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                playback.GetSegmentAsync(source, plan, rendition, plan.SegmentCount, token));
        }
    }
}
