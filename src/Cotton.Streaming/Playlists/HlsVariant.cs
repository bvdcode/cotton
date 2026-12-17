// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Cotton.Streaming
{
    internal record HlsVariant(string Name, long BandwidthBitsPerSecond, string PlaylistUrl,
        long? AverageBandwidthBitsPerSecond = null);
}
