// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Microsoft.Extensions.Logging.Abstractions;
using System.Globalization;

namespace Cotton.Streaming.Tests
{
    public class HlsManifestBuilderTests
    {
        [Test]
        public async Task Build_ProducesVodPlaylistWithSegmentsInOrder()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-h264.avi");
            CancellationToken ct = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            HlsSource source = new(Guid.NewGuid(), () => File.OpenRead(path), null);
            HlsVideoPlan plan = await playback.GetPlanAsync(source, ct);
            string manifest = await playback.GetPlaylistAsync(source, plan.ResolveRendition("original")!,
                i => $"/api/v1/files/abc/hls/seg-{i}.ts?token=T", ct);

            string[] lines = manifest.Split('\n');
            List<double> extinfDurations = new List<double>();
            List<string> urls = new List<string>();
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].StartsWith("#EXTINF:", StringComparison.Ordinal))
                {
                    continue;
                }

                string value = lines[i]["#EXTINF:".Length..].TrimEnd(',');
                extinfDurations.Add(double.Parse(value, CultureInfo.InvariantCulture));
                urls.Add(lines[i + 1]);
            }

            Assert.Multiple(() =>
            {
                Assert.That(manifest, Does.StartWith("#EXTM3U\n"));
                Assert.That(manifest, Does.Contain("#EXT-X-VERSION:3"));
                Assert.That(manifest, Does.Contain("#EXT-X-INDEPENDENT-SEGMENTS"));
                Assert.That(manifest, Does.Contain("#EXT-X-PLAYLIST-TYPE:VOD"));
                Assert.That(manifest, Does.Contain("#EXT-X-TARGETDURATION:6"));
                Assert.That(manifest, Does.EndWith("#EXT-X-ENDLIST\n"));
                Assert.That(extinfDurations, Is.EqualTo(new[] { 6.0, 6.0, 1.0 }).Within(1e-3));
                Assert.That(urls, Is.EqualTo(new[]
                {
                    "/api/v1/files/abc/hls/seg-0.ts?token=T",
                    "/api/v1/files/abc/hls/seg-1.ts?token=T",
                    "/api/v1/files/abc/hls/seg-2.ts?token=T",
                }));
            });
        }

        [Test]
        public async Task BuildMaster_EmitsStreamInfoEntriesInDeclaredOrder()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-mjpeg.avi");
            CancellationToken ct = TestContext.CurrentContext.CancellationToken;
            using HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance);
            HlsSource source = new(Guid.NewGuid(), () => File.OpenRead(path), (64, 48));
            HlsVideoPlan plan = await playback.GetPlanAsync(source, ct);
            string master = plan.BuildMasterPlaylist(q => $"playlist.m3u8?quality={q}");
            string[] lines = master.Split('\n');
            List<string> streamInfos = lines.Where(l => l.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal)).ToList();
            List<string> urls = lines.Where(l => l.Contains("playlist.m3u8", StringComparison.Ordinal)).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(lines[0], Is.EqualTo("#EXTM3U"));
                Assert.That(master, Does.Contain("#EXT-X-VERSION:4"));
                Assert.That(master, Does.Contain("#EXT-X-INDEPENDENT-SEGMENTS"));
                Assert.That(streamInfos, Has.Count.EqualTo(4));
                Assert.That(streamInfos[0], Does.Contain("BANDWIDTH=12000000"));
                Assert.That(streamInfos[0], Does.Contain("NAME=\"Source\""));
                Assert.That(streamInfos[2], Does.Contain("BANDWIDTH=3000000"));
                Assert.That(urls, Is.EqualTo(new[]
                {
                    "playlist.m3u8?quality=source",
                    "playlist.m3u8?quality=high",
                    "playlist.m3u8?quality=medium",
                    "playlist.m3u8?quality=low",
                }));
                Assert.That(master, Does.Not.Contain("#EXT-X-ENDLIST"));
                Assert.That(master, Does.Not.Contain("#EXTINF"));
            });
        }
    }
}
