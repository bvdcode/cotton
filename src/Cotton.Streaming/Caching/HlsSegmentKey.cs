// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Cotton.Streaming
{
    internal readonly record struct HlsSegmentKey(HlsInputKey Input, string Quality, int SegmentIndex);
}
