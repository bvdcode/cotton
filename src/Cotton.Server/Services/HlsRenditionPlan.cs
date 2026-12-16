// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Cotton.Server.Services
{
    internal record HlsRenditionPlan(
        HlsRendition Rendition, string Name, int Bandwidth, IReadOnlyList<MediaTimeRange> Segments,
        bool ResetTransport = false)
    {
        public string Quality => Rendition.ToString().ToLowerInvariant();
    }
}
