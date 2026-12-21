// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Previews;
using Mediana.Core.Memory;
using Mediana.IO;
using System.Globalization;

namespace Cotton.Server.Services.FileMetadata
{
    internal class MediaFileContentMetadataExtractor(ILogger<MediaFileContentMetadataExtractor> _logger) : IFileContentMetadataExtractor
    {
        private const int MaxConcurrentProbes = 2;
        private static readonly SemaphoreSlim ProbeSlots = new(MaxConcurrentProbes, MaxConcurrentProbes);
        private static readonly string[] TitleAliases = ["title"];
        private static readonly string[] ArtistAliases = ["artist", "album_artist", "album artist", "albumartist", "composer", "performer"];
        private static readonly string[] AlbumAliases = ["album"];
        private static readonly string[] AlbumArtistAliases = ["album_artist", "album artist", "albumartist"];
        private static readonly string[] TrackAliases = ["track", "tracknumber", "track_number"];
        private static readonly string[] DiscAliases = ["disc", "discnumber", "disc_number"];
        private static readonly string[] DateAliases = ["date", "creation_time"];
        private static readonly string[] YearAliases = ["year"];
        private static readonly string[] GenreAliases = ["genre"];

        internal TimeSpan ProbeTimeout { get; init; } = TimeSpan.FromSeconds(30);

        public bool Supports(string contentType) =>
            contentType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
            || contentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase);

        public async Task<IReadOnlyDictionary<string, string>> ExtractAsync(
            Stream stream,
            string contentType,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ProbeTimeout);
            MediaMetadataInfo metadata;
            bool probeSlotAcquired = false;
            try
            {
                await ProbeSlots.WaitAsync(timeout.Token);
                probeSlotAcquired = true;
                metadata = await MediaMetadataReader.ReadAsync(stream, timeout.Token);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
            {
                _logger.LogDebug("Media metadata extraction timed out.");
                throw new TimeoutException("Media metadata extraction timed out.", ex);
            }
            catch (Exception ex) when (MediaReadErrors.Classify(ex) is MediaReadErrorKind.InvalidData or MediaReadErrorKind.Unsupported
                || ex is MediaMetadataLimitExceededException or MediaMemoryLimitException)
            {
                _logger.LogDebug("The media metadata reader rejected the input ({ErrorType}).", ex.GetType().Name);
                throw new FileMetadataUnavailableException(ex.Message, ex);
            }
            finally
            {
                if (probeSlotAcquired)
                {
                    ProbeSlots.Release();
                }
            }

            Dictionary<string, string> result = new(metadata.Properties, StringComparer.Ordinal);
            AddNumber(result, FileContentMetadataKeys.MediaDurationSeconds, metadata.DurationSeconds);
            FlatMetadataWriter.WriteText(result, FileContentMetadataKeys.MediaAudioCodec, metadata.AudioCodec?.Trim(), int.MaxValue);
            FlatMetadataWriter.WriteText(result, FileContentMetadataKeys.MediaVideoCodec, metadata.VideoCodec?.Trim(), int.MaxValue);
            AddInt(result, FileContentMetadataKeys.MediaWidth, metadata.Width);
            AddInt(result, FileContentMetadataKeys.MediaHeight, metadata.Height);
            AddTag(result, FileContentMetadataKeys.MediaTitle, metadata.Tags, TitleAliases);
            AddTag(result, FileContentMetadataKeys.MediaArtist, metadata.Tags, ArtistAliases);
            AddTag(result, FileContentMetadataKeys.MediaAlbum, metadata.Tags, AlbumAliases);
            AddTag(result, FileContentMetadataKeys.MediaAlbumArtist, metadata.Tags, AlbumArtistAliases);
            AddTag(result, FileContentMetadataKeys.MediaTrack, metadata.Tags, TrackAliases);
            AddTag(result, FileContentMetadataKeys.MediaDisc, metadata.Tags, DiscAliases);
            AddTag(result, FileContentMetadataKeys.MediaDate, metadata.Tags, DateAliases);
            AddTag(result, FileContentMetadataKeys.MediaYear, metadata.Tags, YearAliases);
            AddTag(result, FileContentMetadataKeys.MediaGenre, metadata.Tags, GenreAliases);

            return result;
        }

        private static void AddTag(
            Dictionary<string, string> target,
            string targetKey,
            IReadOnlyDictionary<string, string> tags,
            IReadOnlyCollection<string> aliases)
        {
            foreach (string alias in aliases)
            {
                if (tags.TryGetValue(alias, out string? value))
                {
                    FlatMetadataWriter.WriteText(target, targetKey, value?.Trim(), int.MaxValue);
                    return;
                }
            }
        }

        private static void AddNumber(Dictionary<string, string> target, string key, double? value)
        {
            if (value is null || value <= 0)
            {
                return;
            }

            target[key] = value.Value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static void AddInt(Dictionary<string, string> target, string key, int? value)
        {
            if (value is null || value <= 0)
            {
                return;
            }

            target[key] = value.Value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
