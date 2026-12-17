// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;

namespace Cotton.Streaming
{
    public class HlsVideoPlan
    {
        internal int VideoStreamIndex { get; }
        internal (int StreamIndex, AudioFormat? Format)? Audio { get; }
        internal IReadOnlyList<HlsRenditionPlan> Renditions { get; }

        internal HlsVideoPlan(int videoStreamIndex, (int StreamIndex, AudioFormat? Format)? audio,
            IReadOnlyList<HlsRenditionPlan> renditions)
        {
            VideoStreamIndex = videoStreamIndex;
            Audio = audio;
            Renditions = renditions;
        }

        public string BuildMasterPlaylist(Func<string, string> playlistUrl) =>
            HlsManifestBuilder.BuildMaster(
                Renditions.Select(r => new HlsVariant(r.Name, r.Bandwidth, playlistUrl(r.Quality), r.AverageBandwidth)),
                Renditions.All(r => r.IndependentSegments));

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
