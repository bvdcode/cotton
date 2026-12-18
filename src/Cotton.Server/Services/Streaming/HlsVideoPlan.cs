// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.Streaming.Hls;
using System.Globalization;
using System.Text;

namespace Cotton.Server.Services.Streaming
{
    internal class HlsVideoPlan(HlsVodSchedule schedule, (int Width, int Height)? dimensions, CancellationToken ct)
    {
        private static readonly HlsRenditionPlan Source = new(HlsRendition.Source, "Source", 12_000_000);
        private static readonly HlsRenditionPlan[] Profiles =
        [
            new(HlsRendition.High, "1080p", 7_000_000),
            new(HlsRendition.Medium, "720p", 3_000_000),
            new(HlsRendition.Low, "480p", 1_400_000),
        ];

        private readonly bool _independent = schedule is HlsVodPlan { IndependentSegments: true };
        public int SegmentCount { get; } = schedule.SegmentCount;
        internal IReadOnlyList<HlsRenditionPlan> Renditions { get; } = SelectRenditions(schedule, dimensions, ct);

        private static HlsRenditionPlan[] SelectRenditions(HlsVodSchedule schedule,
            (int Width, int Height)? dimensions, CancellationToken ct)
        {
            if (schedule.CopiesVideo)
            {
                HlsVodBandwidth rates = schedule.CalculateBandwidth(ct);
                return [new(HlsRendition.Original, "Original", rates.Peak, rates.Average)];
            }

            return HlsRenditionProfile.CanOfferSource(dimensions) ? [Source, .. Profiles] : Profiles;
        }

        public string BuildMasterPlaylist(Func<string, string> playlistUrl)
        {
            StringBuilder result = new("#EXTM3U\n#EXT-X-VERSION:4\n");
            if (_independent)
            {
                result.Append("#EXT-X-INDEPENDENT-SEGMENTS\n");
            }

            foreach (HlsRenditionPlan rendition in Renditions)
            {
                result.Append(CultureInfo.InvariantCulture, $"#EXT-X-STREAM-INF:BANDWIDTH={rendition.Bandwidth}");
                if (rendition.AverageBandwidth is long average)
                {
                    result.Append(CultureInfo.InvariantCulture, $",AVERAGE-BANDWIDTH={average}");
                }
                result.Append(",NAME=\"").Append(rendition.Name).Append("\"\n");
                result.Append(playlistUrl(rendition.Quality)).Append('\n');
            }
            return result.ToString();
        }

        public HlsRenditionPlan? ResolveRendition(string? quality)
        {
            if (string.IsNullOrWhiteSpace(quality))
            {
                return Renditions[0];
            }

            HlsRendition? requested = HlsRenditionProfile.Parse(quality);
            return Renditions.FirstOrDefault(rendition => rendition.Rendition == requested);
        }
    }
}
