// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NUnit.Framework;

namespace Cotton.Server.IntegrationTests
{
    public class HlsSegmentCacheTests
    {
        [TestCase("hls-h264.avi")]
        [TestCase("hls-avc-aac.mkv")]
        public async Task TakeIndexedInput_TransfersOwnershipForAnotherSegment(string filename)
        {
            using HlsSegmentCache cache = CreateCache(sizeLimitBytes: 1024 * 1024);
            Guid manifestId = Guid.NewGuid();
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", filename);
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            VideoTranscoder transcoder = new();
            HlsIndexedInput input = await transcoder.OpenInputAsync(new HlsByteSource(File.OpenRead(path)), token, preferCues: true);
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
            await input.DetachAsync();
            cache.ReturnIndexedInput(manifestId, input);

            await using HlsIndexedInput? first = cache.TakeIndexedInput(manifestId);
            Assert.That(first, Is.SameAs(input));
            Assert.That(cache.TakeIndexedInput(manifestId), Is.Null);
            first!.Attach(File.OpenRead(path));
            byte[] segment = await transcoder.TranscodeSegmentAsync(first, plan, plan.Renditions.Single(), 1, token);
            Assert.That(segment, Is.Not.Empty);
        }

        [Test]
        public async Task DeferredPlaylist_RemainsUsableWhenCueIndexIsReopened()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv");
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            VideoTranscoder transcoder = new();
            HlsVideoPlan plan;
            await using (HlsIndexedInput input = await transcoder.OpenInputAsync(
                new HlsByteSource(File.OpenRead(path)), token, preferCues: true))
            {
                plan = await transcoder.PlanAsync(input, token);
                Assert.That(plan.Renditions.Single().ResetTransport, Is.True);
            }

            await using HlsIndexedInput reopened = await transcoder.OpenInputAsync(
                new HlsByteSource(File.OpenRead(path)), token, preferCues: true);
            byte[] last = await transcoder.TranscodeSegmentAsync(reopened, plan, plan.Renditions.Single(), 1, token);
            Assert.That(last, Is.Not.Empty);
        }

        [Test]
        public void Set_StoresSegmentUnderContentAddressedKey()
        {
            using HlsSegmentCache cache = CreateCache(sizeLimitBytes: 1024);
            string key = HlsSegmentCache.BuildKey(Guid.NewGuid(), "source", 2);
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
            string key = HlsSegmentCache.BuildKey(Guid.NewGuid(), "low", 0);

            cache.Set(key, [1, 2, 3, 4]);

            Assert.That(cache.TryGet(key, out _), Is.False);
        }

        [Test]
        public void BuildKey_SeparatesManifestQualityAndSegment()
        {
            Guid manifestId = Guid.NewGuid();

            Assert.Multiple(() =>
            {
                Assert.That(
                    HlsSegmentCache.BuildKey(manifestId, "source", 1),
                    Is.Not.EqualTo(HlsSegmentCache.BuildKey(manifestId, "source", 2)));
                Assert.That(
                    HlsSegmentCache.BuildKey(manifestId, "source", 1),
                    Is.Not.EqualTo(HlsSegmentCache.BuildKey(manifestId, "low", 1)));
            });
        }

        private static HlsSegmentCache CreateCache(long sizeLimitBytes) =>
            new(Options.Create(new HlsSegmentCacheOptions
            {
                SizeLimitBytes = sizeLimitBytes,
            }), NullLogger<HlsSegmentCache>.Instance);
    }
}
