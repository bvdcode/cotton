// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Services
{
    internal readonly record struct HlsVideoPlanKey(Guid ManifestId, string? Width, string? Height);
}
