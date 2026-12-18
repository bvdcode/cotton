// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Services.Streaming
{
    internal readonly record struct HlsVideoPlanKey(Guid Input, (int Width, int Height)? Dimensions);
}
