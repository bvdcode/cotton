// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Services.Streaming
{
    internal class HlsSegmentCacheOptions
    {
        public long SizeLimitBytes { get; set; } = 512L * 1024 * 1024;
    }
}
