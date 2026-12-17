// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Cotton.Streaming
{
    internal readonly record struct HlsVideoPlanKey(HlsInputKey Input, (int Width, int Height)? Dimensions);
}
