// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;

namespace Cotton.Server.Services
{
    internal record HlsVideoPlan(
        int VideoStreamIndex, (int StreamIndex, AudioFormat? Format)? Audio, IReadOnlyList<HlsRenditionPlan> Renditions)
    {
        public HlsRenditionPlan? ResolveRendition(string? quality)
        {
            if (string.IsNullOrWhiteSpace(quality))
            {
                return Renditions.FirstOrDefault();
            }

            HlsRendition? requested = HlsRenditionProfile.Parse(quality);
            return Renditions.FirstOrDefault(rendition => rendition.Rendition == requested);
        }
    }
}
