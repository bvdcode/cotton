// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Services;
using Cotton.Server.Services.FileMetadata;
using Mediana.Core.Video;
using System.Globalization;
using NUnit.Framework;

namespace Cotton.Server.IntegrationTests
{
    public class HlsRenditionProfileTests
    {
        [TestCase("source", HlsRendition.Source)]
        [TestCase("Source", HlsRendition.Source)]
        [TestCase("ORIGINAL", HlsRendition.Source)]
        [TestCase("high", HlsRendition.High)]
        [TestCase("medium", HlsRendition.Medium)]
        [TestCase("med", HlsRendition.Medium)]
        [TestCase("low", HlsRendition.Low)]
        [TestCase(null, HlsRendition.Source)]
        [TestCase("", HlsRendition.Source)]
        [TestCase("garbage", HlsRendition.Source)]
        public void Parse_NormalizesKnownAliases(string? input, HlsRendition expected)
        {
            Assert.That(HlsRenditionProfile.Parse(input), Is.EqualTo(expected));
        }

        [TestCase(HlsRendition.Low, 854, 480, 96_000)]
        [TestCase(HlsRendition.Medium, 1280, 720, 128_000)]
        [TestCase(HlsRendition.High, 1920, 1080, 192_000)]
        [TestCase(HlsRendition.Source, null, null, 192_000)]
        public void Plan_UsesExpectedDimensionsAndAudioBitrate(
            HlsRendition rendition, int? expectedWidth, int? expectedHeight, int expectedAudioBitRate)
        {
            HlsRenditionProfile.EncoderPlan plan = HlsRenditionProfile.Plan(rendition);

            Assert.Multiple(() =>
            {
                Assert.That(plan.MaximumWidth, Is.EqualTo(expectedWidth));
                Assert.That(plan.MaximumHeight, Is.EqualTo(expectedHeight));
                Assert.That(plan.AudioBitRate, Is.EqualTo(expectedAudioBitRate));
            });
        }

        [TestCase(HlsRendition.Source, 64, 48, 30, true)]
        [TestCase(HlsRendition.Source, 5472, 3648, 12, false)]
        [TestCase(HlsRendition.Source, null, null, 30, false)]
        [TestCase(HlsRendition.Source, 64, 48, null, false)]
        [TestCase(HlsRendition.High, 5472, 3648, 12, true)]
        [TestCase(HlsRendition.High, 5472, 3648, 60, false)]
        [TestCase(HlsRendition.High, null, null, null, true)]
        [TestCase(HlsRendition.Medium, 5472, 3648, 60, true)]
        [TestCase(HlsRendition.Low, 5472, 3648, 120, true)]
        public void CanAdvertise_RespectsKnownGeometryAndCadence(
            HlsRendition rendition, int? width, int? height, int? framesPerSecond, bool expected)
        {
            Dictionary<string, string> metadata = new()
            {
                [FileContentMetadataKeys.MediaWidth] = width?.ToString(CultureInfo.InvariantCulture) ?? "",
                [FileContentMetadataKeys.MediaHeight] = height?.ToString(CultureInfo.InvariantCulture) ?? "",
            };

            FrameRate? frameRate = framesPerSecond is int rate ? new FrameRate(rate, 1) : null;
            Assert.That(HlsRenditionProfile.CanAdvertise(rendition, frameRate, metadata),
                Is.EqualTo(expected));
        }
    }
}
