// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Cotton.Streaming
{
    public class HlsRenditionPlan
    {
        internal HlsRendition Rendition { get; }
        internal string Name { get; }
        internal int Bandwidth { get; }
        internal IReadOnlyList<MediaTimeRange> Segments { get; }
        internal bool ResetTransport { get; }

        internal HlsRenditionPlan(HlsRendition rendition, string name, int bandwidth,
            IReadOnlyList<MediaTimeRange> segments, bool resetTransport = false)
        {
            Rendition = rendition;
            Name = name;
            Bandwidth = bandwidth;
            Segments = segments;
            ResetTransport = resetTransport;
        }

        public string Quality => Rendition.ToString().ToLowerInvariant();
        public int SegmentCount => Segments.Count;

        public string BuildPlaylist(Func<int, string> segmentUrl) =>
            HlsManifestBuilder.Build(Segments, segmentUrl, ResetTransport);
    }
}
