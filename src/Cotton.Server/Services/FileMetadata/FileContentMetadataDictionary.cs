// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Previews;
using Cotton.Server.Helpers;

namespace Cotton.Server.Services.FileMetadata
{
    internal static class FileContentMetadataDictionary
    {
        public static Dictionary<string, string> ReplaceManagedValues(
            Dictionary<string, string>? current,
            IReadOnlyDictionary<string, string> extracted)
        {
            Dictionary<string, string> result = current is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(current, StringComparer.Ordinal);

            foreach (string key in result.Keys.Where(IsManagedKey).ToArray())
            {
                result.Remove(key);
            }

            foreach ((string key, string value) in extracted)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    result[key] = value;
                }
            }

            result[FileContentMetadataKeys.ExtractionVersion] = FileContentMetadataKeys.CurrentExtractionVersion;
            return result;
        }

        public static Dictionary<string, string> MarkProcessed(Dictionary<string, string>? current, string? error = null)
        {
            Dictionary<string, string> result = ReplaceManagedValues(current, new Dictionary<string, string>());
            if (error is not null)
            {
                result[FileContentMetadataKeys.ExtractionError] = ProcessingErrorText.ForStorage(error);
            }
            return result;
        }

        public static bool HasCurrentVersion(Dictionary<string, string>? metadata, bool isMedia = false)
        {
            if (metadata is null || !metadata.TryGetValue(FileContentMetadataKeys.ExtractionVersion, out string? version))
            {
                return false;
            }
            if (version == FileContentMetadataKeys.CurrentExtractionVersion)
            {
                return true;
            }

            string? format = metadata.GetValueOrDefault(MediaMetadataReader.FormatNameKey);
            return version == FileContentMetadataKeys.PreviousExtractionVersion
                && !FileContentMetadataKeys.UpdatedMediaFormats.Contains(format)
                && !(FileContentMetadataKeys.FormatsWithNewVideoDimensions.Contains(format)
                    && metadata.GetValueOrDefault(FileContentMetadataKeys.MediaVideoCodec) is not null
                    && (metadata.GetValueOrDefault(FileContentMetadataKeys.MediaWidth) is null
                        || metadata.GetValueOrDefault(FileContentMetadataKeys.MediaHeight) is null))
                && !(isMedia && metadata.GetValueOrDefault(FileContentMetadataKeys.ExtractionError) is not null);
        }

        public static bool IsProjectionKey(string key)
        {
            return !key.StartsWith("contentMetadata.", StringComparison.Ordinal);
        }

        private static bool IsManagedKey(string key)
        {
            if (key == FileContentMetadataKeys.ExtractionVersion)
            {
                return true;
            }

            foreach (string prefix in FileContentMetadataKeys.ManagedPrefixes)
            {
                if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
