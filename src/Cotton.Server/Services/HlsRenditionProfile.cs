// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Services.FileMetadata;
using Mediana.Core.Video;
using System.Globalization;

namespace Cotton.Server.Services
{
    public static class HlsRenditionProfile
    {
        private const int MacroblockSize = 16;
        private const int Level41MaximumFrameMacroblocks = 8192;
        private const int Level41MaximumDimensionMacroblocks = 256;
        private const int Level41MaximumMacroblocksPerSecond = 245_760;

        public record EncoderPlan(int? MaximumWidth, int? MaximumHeight, int Quantizer, int AudioBitRate);

        public static HlsRendition Parse(string? value) =>
            value?.Trim().ToLowerInvariant() switch
            {
                "source" or "original" => HlsRendition.Source,
                "high" => HlsRendition.High,
                "medium" or "med" => HlsRendition.Medium,
                "low" => HlsRendition.Low,
                _ => HlsRendition.Source,
            };

        public static EncoderPlan Plan(HlsRendition rendition) =>
            rendition switch
            {
                HlsRendition.Source => new(null, null, 30, 192_000),
                HlsRendition.High => new(1920, 1080, 32, 192_000),
                HlsRendition.Medium => new(1280, 720, 31, 128_000),
                HlsRendition.Low => new(854, 480, 34, 96_000),
                _ => throw new ArgumentOutOfRangeException(nameof(rendition)),
            };

        internal static bool CanAdvertise(
            HlsRendition rendition, FrameRate? frameRate, IReadOnlyDictionary<string, string>? metadata)
        {
            EncoderPlan profile = Plan(rendition);
            if (profile.MaximumWidth is int maximumWidth && profile.MaximumHeight is int maximumHeight)
            {
                return FitsEncoder(maximumWidth, maximumHeight, frameRate);
            }

            return metadata is not null
                && int.TryParse(metadata.GetValueOrDefault(FileContentMetadataKeys.MediaWidth),
                    NumberStyles.None, CultureInfo.InvariantCulture, out int width)
                && int.TryParse(metadata.GetValueOrDefault(FileContentMetadataKeys.MediaHeight),
                    NumberStyles.None, CultureInfo.InvariantCulture, out int height)
                && FitsEncoder(width, height, frameRate);
        }

        private static bool FitsEncoder(int width, int height, FrameRate? frameRate)
        {
            if (width <= 0 || height <= 0 || (width & 1) != 0 || (height & 1) != 0)
            {
                return false;
            }

            long macroblockWidth = ((long)width + MacroblockSize - 1) / MacroblockSize;
            long macroblockHeight = ((long)height + MacroblockSize - 1) / MacroblockSize;
            long macroblocks = macroblockWidth * macroblockHeight;

            return macroblockWidth <= Level41MaximumDimensionMacroblocks
                && macroblockHeight <= Level41MaximumDimensionMacroblocks
                && macroblocks <= Level41MaximumFrameMacroblocks
                && (frameRate is not FrameRate rate
                    || macroblocks * rate.Numerator <= (long)Level41MaximumMacroblocksPerSecond * rate.Denominator);
        }
    }
}
