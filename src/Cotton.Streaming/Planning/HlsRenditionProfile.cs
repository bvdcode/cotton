// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Video;

namespace Cotton.Streaming
{
    internal static class HlsRenditionProfile
    {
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

        public static HlsEncoderPlan Plan(HlsRendition rendition) =>
            rendition switch
            {
                HlsRendition.Source => new(null, null, 30, 192_000),
                HlsRendition.High => new(1920, 1080, 32, 192_000),
                HlsRendition.Medium => new(1280, 720, 31, 128_000),
                HlsRendition.Low => new(854, 480, 34, 96_000),
                _ => throw new ArgumentOutOfRangeException(nameof(rendition)),
            };

        internal static bool CanAdvertise(
            HlsRendition rendition, FrameRate? frameRate, (int Width, int Height)? dimensions)
        {
            HlsEncoderPlan profile = Plan(rendition);
            if (profile.MaximumWidth is int maximumWidth && profile.MaximumHeight is int maximumHeight)
            {
                return frameRate is not FrameRate rate || FitsEncoder(maximumWidth, maximumHeight, rate);
            }

            return frameRate is FrameRate sourceRate
                && dimensions is { } size && FitsEncoder(size.Width, size.Height, sourceRate);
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
