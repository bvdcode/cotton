// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana;

namespace Cotton.Server.Services.Streaming
{
    internal record HlsRenditionPlan(HlsRendition Rendition, string Name, long Bandwidth, long? AverageBandwidth = null)
    {
        public string Quality => Rendition.ToString().ToLowerInvariant();
        public MediaHlsOptions Options => HlsRenditionProfile.Options(Rendition);
    }
}
