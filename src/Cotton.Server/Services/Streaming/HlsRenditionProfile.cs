// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana;

namespace Cotton.Server.Services.Streaming
{
    internal static class HlsRenditionProfile
    {
        internal const int SegmentSizeLimit = 64 * 1024 * 1024;
        private const int MaximumWidth = 1920;
        private const int MaximumHeight = 1080;

        public static MediaHlsOptions Automatic { get; } = new()
        {
            BrowserCompatible = true,
            MaximumSegmentBytes = SegmentSizeLimit,
            BufferBudgetBytes = 256L * 1024 * 1024,
        };

        private static readonly MediaHlsOptions High = Resize(MaximumWidth, MaximumHeight, 32);
        private static readonly MediaHlsOptions Medium = Resize(1280, 720, 31);
        private static readonly MediaHlsOptions Low = Resize(854, 480, 34);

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

        public static MediaHlsOptions Options(HlsRendition rendition) =>
            rendition switch
            {
                HlsRendition.Original or HlsRendition.Source => Automatic,
                HlsRendition.High => High,
                HlsRendition.Medium => Medium,
                HlsRendition.Low => Low,
                _ => throw new ArgumentOutOfRangeException(nameof(rendition)),
            };

        public static bool CanOfferSource((int Width, int Height)? dimensions) =>
            dimensions is { Width: > 0, Height: > 0 } size
            && size.Width % 2 == 0 && size.Height % 2 == 0
            && Math.Max(size.Width, size.Height) <= MaximumWidth
            && Math.Min(size.Width, size.Height) <= MaximumHeight;

        private static MediaHlsOptions Resize(int width, int height, int quantizer) =>
            Automatic with { MaximumWidth = width, MaximumHeight = height, VideoQuantizer = quantizer };
    }
}
