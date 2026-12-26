// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.ContentTypes
{
    public static class VideoContentTypes
    {
        public const string Avi = "video/x-msvideo";
        public const string Matroska = "video/x-matroska";

        private static readonly string[] Hls =
        [
            Avi, "video/avi", "video/msvideo", "video/vnd.avi",
            Matroska, "video/mkv", "video/matroska",
        ];

        public static IReadOnlyList<string> All { get; } =
        [
            "video/mp4", "video/webm", "video/ogg",
            "video/mov", "video/quicktime", "video/x-quicktime",
            .. Hls,
        ];

        public static bool RequiresHls(string? contentType) =>
            contentType is not null && Hls.Contains(contentType);
    }
}
