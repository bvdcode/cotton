// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Services.Streaming
{
    internal readonly record struct HlsSegmentKey(Guid Input, HlsRendition Quality, int SegmentIndex);
}
