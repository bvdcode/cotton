// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Microsoft.Extensions.Logging.Abstractions;

namespace Cotton.Streaming.Tests
{
    public class HlsPlaybackTests
    {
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
            HlsSource source = new(Guid.NewGuid(), OpenRead, true, null);
            HlsVideoPlan plan = await playback.GetPlanAsync(source, token);
            HlsRenditionPlan original = plan.ResolveRendition("original")!;
            Assert.That(plan.BuildMasterPlaylist(quality => $"{quality}.m3u8"), Does.Contain("original.m3u8"));
            Assert.That(original.BuildPlaylist(index => $"{index}.ts"), Does.Contain("0.ts"));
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
        public async Task SameFile_CueAndPacketPlansUseSeparateIndexesAndSegments()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(2, 2, new(), NullLoggerFactory.Instance);
            HlsSource source = new(Guid.NewGuid(), () => File.OpenRead(path), true, null);
            HlsVideoPlan cues = await playback.GetPlanAsync(source, token);
            HlsRenditionPlan deferred = cues.ResolveRendition("original")!;
            Assert.That(deferred.BuildPlaylist(index => $"{index}.ts"), Does.Contain("#EXT-X-DISCONTINUITY"));
            byte[] first = await playback.GetSegmentAsync(source, cues, deferred, 1, token);

            HlsSource indexed = source with { PreferCues = false };
            HlsVideoPlan packets = await playback.GetPlanAsync(indexed, token);
            HlsRenditionPlan continuous = packets.ResolveRendition("original")!;
            Assert.That(continuous.BuildPlaylist(index => $"{index}.ts"), Does.Not.Contain("#EXT-X-DISCONTINUITY"));
            byte[] second = await playback.GetSegmentAsync(indexed, packets, continuous, 1, token);
            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(await playback.GetSegmentAsync(source, cues, deferred, 1, token), Is.SameAs(first));
        }
    }
}
