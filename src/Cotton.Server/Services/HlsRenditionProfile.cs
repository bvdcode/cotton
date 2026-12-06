// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Services.FileMetadata;
using Mediana.Codecs.H264;
using Mediana.Core.Video;
using System.Globalization;

namespace Cotton.Server.Services
{
    public static class HlsRenditionProfile
    {
        public record EncoderPlan(int? MaximumWidth, int? MaximumHeight, int Quantizer, int AudioBitRate);

        public static HlsRendition? Parse(string? value) =>
            value?.Trim().ToLowerInvariant() switch
            {
                "source" => HlsRendition.Source,
                "original" => HlsRendition.Original,
                "high" => HlsRendition.High,
                "medium" or "med" => HlsRendition.Medium,
                "low" => HlsRendition.Low,
                _ => null,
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
                return frameRate is not FrameRate rate || FitsEncoder(maximumWidth, maximumHeight, rate);
            }

            return frameRate is FrameRate sourceRate
                && metadata is not null
                && int.TryParse(metadata.GetValueOrDefault(FileContentMetadataKeys.MediaWidth),
                    NumberStyles.None, CultureInfo.InvariantCulture, out int width)
                && int.TryParse(metadata.GetValueOrDefault(FileContentMetadataKeys.MediaHeight),
                    NumberStyles.None, CultureInfo.InvariantCulture, out int height)
                && FitsEncoder(width, height, sourceRate);
        }

        private static bool FitsEncoder(int width, int height, FrameRate frameRate)
        {
            if (width <= 0 || height <= 0 || (width & 1) != 0 || (height & 1) != 0)
            {
                return false;
            }

            VideoFormat format = new(width, height, VideoPixelFormat.Yuv420P8);
            H264VideoPlan plan = H264VideoPlanner.Plan(format, frameRate);
            return plan.IsSupported && plan.Width == width && plan.Height == height;
        }
    }
}
