// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cotton.Streaming.Tests
{
    public class HlsSegmentCacheTests
    {
        [TestCase("hls-h264.avi")]
        [TestCase("hls-avc-aac.mkv")]
        public async Task TakeSession_TransfersOwnershipForAnotherSegment(string filename)
        {
            using HlsSegmentCache cache = CreateCache(sizeLimitBytes: 1024 * 1024);
            MediaHlsOptions options = HlsRenditionProfile.Options(HlsRendition.Original);
            (Guid, MediaHlsOptions) key = (Guid.NewGuid(), options);
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", filename);
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            await using FileStream source = File.OpenRead(path);
            MediaHlsSession session = await MediaFile.OpenHlsAsync(source, options, token);
            await session.DetachInputAsync();
            cache.ReturnSession(key, session);

            await using MediaHlsSession? first = cache.TakeSession(key);
            Assert.That(first, Is.SameAs(session));
            Assert.That(cache.TakeSession(key), Is.Null);
            Assert.That(first!.HasInput, Is.False);
            await using FileStream replacement = File.OpenRead(path);
            first.AttachInput(replacement);
            using MemoryStream output = new();
            await first.WriteSegmentAsync(1, output, token);
            Assert.That(output.Length, Is.Positive);
        }

        [TestCase("hls-avc-aac.mkv")]
        [TestCase("hls-avc-mp2.mkv")]
        [TestCase("hls-h264.avi")]
        public async Task OriginalPlaylist_RemainsUsableWhenIndexIsReopened(string filename)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", filename);
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            HlsSource source = new(Guid.NewGuid(), () => File.OpenRead(path), null);
            HlsVideoPlan plan;
            HlsRenditionPlan original;
            byte[] expected;
            using (HlsPlayback playback = new(1, 1, new(), NullLoggerFactory.Instance))
            {
                plan = await playback.GetPlanAsync(source, token);
                original = plan.ResolveRendition("original")!;
                Assert.That(original, Is.Not.Null);
                expected = await playback.GetSegmentAsync(source, plan, original, plan.SegmentCount - 1, token);
            }

            using HlsPlayback reopened = new(1, 1, new(), NullLoggerFactory.Instance);
            byte[] last = await reopened.GetSegmentAsync(source, plan, original, plan.SegmentCount - 1, token);
            Assert.That(last, Is.Not.Empty);
            Assert.That(last, Is.EqualTo(expected));
        }

        [Test]
        public void Set_StoresSegmentUnderContentAddressedKey()
        {
            using HlsSegmentCache cache = CreateCache(sizeLimitBytes: 1024);
            HlsSegmentKey key = new(Guid.NewGuid(), HlsRendition.Source, 2);
            byte[] bytes = [1, 2, 3, 4];

            cache.Set(key, bytes);

            Assert.Multiple(() =>
            {
                Assert.That(cache.TryGet(key, out byte[]? cached), Is.True);
                Assert.That(cached, Is.EqualTo(bytes));
            });
        }

        [Test]
        public void Set_SkipsEntriesLargerThanCacheLimit()
        {
            using HlsSegmentCache cache = CreateCache(sizeLimitBytes: 3);
            HlsSegmentKey key = new(Guid.NewGuid(), HlsRendition.Low, 0);

            cache.Set(key, [1, 2, 3, 4]);

            Assert.That(cache.TryGet(key, out _), Is.False);
        }

        [Test]
        public void SegmentKey_SeparatesInputQualityAndSegment()
        {
            Guid inputKey = Guid.NewGuid();

            HlsSegmentKey key = new(inputKey, HlsRendition.Source, 1);
            Assert.Multiple(() =>
            {
                Assert.That(key, Is.Not.EqualTo(key with { SegmentIndex = 2 }));
                Assert.That(key, Is.Not.EqualTo(key with { Quality = HlsRendition.Low }));
                Assert.That(key, Is.Not.EqualTo(key with { Input = Guid.NewGuid() }));
            });
        }

        private static HlsSegmentCache CreateCache(long sizeLimitBytes) =>
            new(new HlsSegmentCacheOptions
            {
                SizeLimitBytes = sizeLimitBytes,
            }, NullLogger<HlsSegmentCache>.Instance);
    }
}
