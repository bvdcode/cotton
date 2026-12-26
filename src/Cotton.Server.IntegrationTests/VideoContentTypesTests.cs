// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.ContentTypes;
using Cotton.Server.Mappings;
using Mapster;

namespace Cotton.Server.IntegrationTests
{
    public class VideoContentTypesTests
    {
        [TestCase("video/mp4", false)]
        [TestCase("video/webm", false)]
        [TestCase("video/ogg", false)]
        [TestCase("video/quicktime", false)]
        [TestCase("video/x-msvideo", true)]
        [TestCase("video/avi", true)]
        [TestCase("video/msvideo", true)]
        [TestCase("video/vnd.avi", true)]
        [TestCase("video/x-matroska", true)]
        [TestCase("video/mkv", true)]
        [TestCase("video/matroska", true)]
        [TestCase("video/x-flv", false)]
        [TestCase("image/png", false)]
        [TestCase(null, false)]
        public void RequiresHls_OnlyForSupportedNonNativeFormats(string? contentType, bool expected)
        {
            Assert.That(VideoContentTypes.RequiresHls(contentType), Is.EqualTo(expected));
        }

        [TestCase("sample.mp4", true, false)]
        [TestCase("sample.webm", true, false)]
        [TestCase("sample.ogv", true, false)]
        [TestCase("sample.mov", true, false)]
        [TestCase("sample.avi", true, true)]
        [TestCase("sample.avi", false, true)]
        [TestCase("sample.mkv", true, true)]
        [TestCase("sample.mkv", false, true)]
        [TestCase("sample.flv", true, false)]
        [TestCase("sample.pdf", true, false)]
        public void MapsterProjection_SelectsPlaybackIndependentlyOfPreview(
            string fileName,
            bool hasPreview,
            bool expected)
        {
            MapsterConfig.Register();

            NodeFile nodeFile = new NodeFile
            {
                FileManifest = new FileManifest
                {
                    ProposedContentHash = [4, 5, 6],
                    SmallFilePreviewHash = hasPreview ? [1, 2, 3] : null,
                },
            };
            nodeFile.SetName(fileName);

            NodeFileManifestDto dto = nodeFile.Adapt<NodeFileManifestDto>();

            Assert.That(dto.RequiresVideoTranscoding, Is.EqualTo(expected));
        }
    }
}
