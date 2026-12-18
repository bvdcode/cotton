// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana;

namespace Cotton.Streaming.Tests
{
    internal class HlsRenditionProfileTests
    {
        [TestCase("source", HlsRendition.Source)]
        [TestCase("Source", HlsRendition.Source)]
        [TestCase("ORIGINAL", HlsRendition.Original)]
        [TestCase("high", HlsRendition.High)]
        [TestCase("medium", HlsRendition.Medium)]
        [TestCase("med", HlsRendition.Medium)]
        [TestCase("low", HlsRendition.Low)]
        [TestCase(null, null)]
        [TestCase("", null)]
        [TestCase("garbage", null)]
        public void Parse_NormalizesKnownAliases(string? input, HlsRendition? expected)
        {
            Assert.That(HlsRenditionProfile.Parse(input), Is.EqualTo(expected));
        }

        [TestCase(HlsRendition.Low, 854, 480, 34)]
        [TestCase(HlsRendition.Medium, 1280, 720, 31)]
        [TestCase(HlsRendition.High, 1920, 1080, 32)]
        [TestCase(HlsRendition.Source, null, null, null)]
        [TestCase(HlsRendition.Original, null, null, null)]
        public void Options_KeepBrowserAndSizeLimitsWithoutForcingAudioEncoding(
            HlsRendition rendition, int? expectedWidth, int? expectedHeight, int? quantizer)
        {
            MediaHlsOptions options = HlsRenditionProfile.Options(rendition);
            Assert.Multiple(() =>
            {
                Assert.That(options.MaximumWidth, Is.EqualTo(expectedWidth));
                Assert.That(options.MaximumHeight, Is.EqualTo(expectedHeight));
                Assert.That(options.VideoQuantizer, Is.EqualTo(quantizer));
                Assert.That(options.BrowserCompatible, Is.True);
                Assert.That(options.AudioBitRate, Is.Null);
                Assert.That(options.MaximumSegmentBytes, Is.EqualTo(64 * 1024 * 1024));
                Assert.That(options.BufferBudgetBytes, Is.EqualTo(256 * 1024 * 1024));
            });
        }

        [TestCase(64, 48, true)]
        [TestCase(1080, 1920, true)]
        [TestCase(1920, 1080, true)]
        [TestCase(5472, 3648, false)]
        [TestCase(1919, 1080, false)]
        [TestCase(0, 0, false)]
        [TestCase(null, null, false)]
        public void CanOfferSource_RequiresKnownBrowserSizedDimensions(int? width, int? height, bool expected)
        {
            (int Width, int Height)? dimensions = width is int w && height is int h ? (w, h) : null;
            Assert.That(HlsRenditionProfile.CanOfferSource(dimensions), Is.EqualTo(expected));
        }
    }
}
