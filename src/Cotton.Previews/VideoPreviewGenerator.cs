// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.ContentTypes;

namespace Cotton.Previews
{
    public class VideoPreviewGenerator : IPreviewGenerator
    {
        public string Id => "video";

        public int Version => 6;

        public int Priority => 0;

        public IEnumerable<string> SupportedContentTypes => VideoContentTypes.All;

        public Task<byte[]> GeneratePreviewWebPAsync(Stream stream, int size = 150) =>
            MediaPreviewReader.ReadAsync(stream, size, seekToMiddle: true);
    }
}
