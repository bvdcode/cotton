// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Previews;
using Cotton.Server.Handlers.Files;
using static Cotton.Server.IntegrationTests.Helpers.PreviewFixtures;

namespace Cotton.Server.IntegrationTests
{
    public class MetadataVersioningTests : PreviewTestBase
    {
        [TestCase(null)]
        [TestCase("0")]
        [TestCase("1")]
        [TestCase("invalid")]
        public async Task Job_ReextractsOlderMetadataAndPreservesCustomValues(string? oldVersion)
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            NodeFileManifestDto file = await Pipeline.UploadAndCreateFileAsync(root.Id, "photo.png", "image/png",
                CreateGradientPngBytes(32, 24));
            await Pipeline.UpdateFileManifestAsync(file.Id, manifest =>
            {
                manifest.Metadata = new Dictionary<string, string>
                {
                    ["contentMetadata.extractionProcessed"] = "true",
                    ["image.width"] = "999",
                    ["image.removedTag"] = "old value",
                    ["image.XMP.0.packet"] = new string('x', 1000000),
                    ["image.ICC Profile.0.tags.Red TRC.1918128707.description"] = new string('x', 200000),
                    ["media.streams.0.extradata"] = new string('x', 100000),
                    ["custom.label"] = "Keep this",
                };
                if (oldVersion is not null)
                {
                    manifest.Metadata[FileContentMetadataKeys.ExtractionVersion] = oldVersion;
                }
            });

            await Pipeline.ExecuteExtractFileMetadataJobAsync();

            FileManifestMetadataState state = await Pipeline.GetFileManifestMetadataStateAsync(file.Id);
            Assert.Multiple(() =>
            {
                Assert.That(state.Metadata![FileContentMetadataKeys.ExtractionVersion], Is.EqualTo(FileContentMetadataKeys.CurrentExtractionVersion));
                Assert.That(state.Metadata["image.width"], Is.EqualTo("32"));
                Assert.That(state.Metadata["custom.label"], Is.EqualTo("Keep this"));
                Assert.That(state.Metadata, Does.Not.ContainKey("image.removedTag"));
                Assert.That(state.Metadata, Does.Not.ContainKey("image.XMP.0.packet"));
                Assert.That(state.Metadata.Keys, Has.None.StartsWith("image.ICC Profile."));
                Assert.That(state.Metadata, Does.Not.ContainKey("media.streams.0.extradata"));
                Assert.That(state.Metadata, Does.Not.ContainKey("contentMetadata.extractionProcessed"));
            });

            Dictionary<string, string> firstResult = new(state.Metadata!);
            await Pipeline.ExecuteExtractFileMetadataJobAsync();
            Assert.That((await Pipeline.GetFileManifestMetadataStateAsync(file.Id)).Metadata, Is.EquivalentTo(firstResult));
        }

        [TestCase("numbers.m4a", "audio/mp4", "mp4", "media.track", "3/12", "media.disc", "1/2")]
        [TestCase("numbers.mp4", "video/mp4", "mp4", "media.track", "7", "media.disc", "2")]
        [TestCase("info.wav", "audio/wav", "wave", "media.title", "Sample", "media.artist", "Artist")]
        public async Task Job_RefreshesOnlyOutdatedContainerTags(string name, string contentType, string format,
            string firstKey, string firstValue, string secondKey, string secondValue)
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
            NodeFileManifestDto file = await Pipeline.UploadAndCreateFileAsync(root.Id, name, contentType, bytes);
            await Pipeline.UpdateFileManifestAsync(file.Id, manifest => manifest.Metadata = new Dictionary<string, string>
            {
                [FileContentMetadataKeys.ExtractionVersion] = "2",
                [MediaMetadataReader.FormatNameKey] = format,
                ["custom.label"] = "Keep",
            });

            await Pipeline.ExecuteExtractFileMetadataJobAsync();

            Dictionary<string, string> metadata = (await Pipeline.GetFileManifestMetadataStateAsync(file.Id)).Metadata!;
            Assert.Multiple(() =>
            {
                Assert.That(metadata[FileContentMetadataKeys.ExtractionVersion], Is.EqualTo(FileContentMetadataKeys.CurrentExtractionVersion));
                Assert.That(metadata.GetValueOrDefault(MediaMetadataReader.FormatNameKey), Is.EqualTo(format));
                Assert.That(metadata.GetValueOrDefault(firstKey), Is.EqualTo(firstValue));
                Assert.That(metadata.GetValueOrDefault(secondKey), Is.EqualTo(secondValue));
                Assert.That(metadata["custom.label"], Is.EqualTo("Keep"));
            });
        }

        [TestCase("numbers.mp4", "video/mp4", "mov,mp4,m4a,3gp,3g2,mj2", "mp4", "media.track", "7")]
        [TestCase("info.wav", "audio/wav", "wav", "wave", "media.title", "Sample")]
        public async Task Job_ReextractsLegacyFfprobeFormatNames(
            string name, string contentType, string legacyFormat, string currentFormat, string metadataKey, string expectedValue)
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
            NodeFileManifestDto file = await Pipeline.UploadAndCreateFileAsync(root.Id, name, contentType, bytes);
            await Pipeline.UpdateFileManifestAsync(file.Id, manifest => manifest.Metadata = new()
            {
                [FileContentMetadataKeys.ExtractionVersion] = FileContentMetadataKeys.PreviousExtractionVersion,
                [MediaMetadataReader.FormatNameKey] = legacyFormat,
                ["custom.label"] = "Keep",
            });

            await Pipeline.ExecuteExtractFileMetadataJobAsync();

            Dictionary<string, string> metadata = (await Pipeline.GetFileManifestMetadataStateAsync(file.Id)).Metadata!;
            Assert.Multiple(() =>
            {
                Assert.That(metadata[FileContentMetadataKeys.ExtractionVersion], Is.EqualTo(FileContentMetadataKeys.CurrentExtractionVersion));
                Assert.That(metadata[MediaMetadataReader.FormatNameKey], Is.EqualTo(currentFormat));
                Assert.That(metadata[metadataKey], Is.EqualTo(expectedValue));
                Assert.That(metadata["custom.label"], Is.EqualTo("Keep"));
            });
        }

        [TestCase(true, false)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public async Task Extraction_RefreshesOldVideoMissingDimensions(bool background, bool previousFailure)
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-mjpeg.avi"));
            NodeFileManifestDto file = await Pipeline.UploadAndCreateFileAsync(root.Id, "old.avi", "video/x-msvideo", bytes);
            await Pipeline.UpdateFileManifestAsync(file.Id, manifest =>
            {
                manifest.Metadata = new()
                {
                    [FileContentMetadataKeys.ExtractionVersion] = "2",
                    ["custom.label"] = "Keep",
                };
                if (previousFailure)
                {
                    manifest.Metadata[FileContentMetadataKeys.ExtractionError] = "Previously unavailable";
                }
                else
                {
                    manifest.Metadata[MediaMetadataReader.FormatNameKey] = "avi";
                    manifest.Metadata[FileContentMetadataKeys.MediaVideoCodec] = "mjpeg";
                }
            });

            if (background)
            {
                await Pipeline.ExecuteExtractFileMetadataJobAsync();
            }
            else
            {
                using HttpResponseMessage response = await _client!.PostAsync($"/api/v1/files/{file.Id}/metadata/extract", null);
                response.EnsureSuccessStatusCode();
            }

            Dictionary<string, string> metadata = (await Pipeline.GetFileManifestMetadataStateAsync(file.Id)).Metadata!;
            Assert.Multiple(() =>
            {
                Assert.That(metadata[FileContentMetadataKeys.ExtractionVersion], Is.EqualTo(FileContentMetadataKeys.CurrentExtractionVersion));
                Assert.That(metadata[FileContentMetadataKeys.MediaWidth], Is.EqualTo("64"));
                Assert.That(metadata[FileContentMetadataKeys.MediaHeight], Is.EqualTo("48"));
                Assert.That(metadata["custom.label"], Is.EqualTo("Keep"));
                Assert.That(metadata, Does.Not.ContainKey(FileContentMetadataKeys.ExtractionError));
            });
        }

        [TestCase("2")]
        [TestCase(FileContentMetadataKeys.CurrentExtractionVersion)]
        public async Task UnchangedImageExtractor_SkipsExtractionInJobAndEndpoint(string version)
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            NodeFileManifestDto file = await Pipeline.UploadAndCreateFileAsync(root.Id, "current.png", "image/png",
                CreateGradientPngBytes(32, 24));
            Dictionary<string, string> current = new()
            {
                [FileContentMetadataKeys.ExtractionVersion] = version,
                ["image.width"] = "777",
            };
            await Pipeline.UpdateFileManifestAsync(file.Id, manifest => manifest.Metadata = current);

            await Pipeline.ExecuteExtractFileMetadataJobAsync();
            using HttpResponseMessage response = await _client!.PostAsync($"/api/v1/files/{file.Id}/metadata/extract", null);
            response.EnsureSuccessStatusCode();
            NodeFileManifestDto returned = (await response.Content.ReadFromJsonAsync<NodeFileManifestDto>())!;

            Assert.That(returned.Metadata, Is.EquivalentTo(current));
            Assert.That((await Pipeline.GetFileManifestMetadataStateAsync(file.Id)).Metadata, Is.EquivalentTo(current));
        }

        [Test]
        public async Task Job_SelectsHeicWithPreviousProcessedFlag()
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            NodeFileManifestDto file = await Pipeline.UploadAndCreateFileAsync(root.Id, "photo.heic", "image/heic",
                CreateGradientPngBytes(32, 24));
            await Pipeline.UpdateFileManifestAsync(file.Id, manifest => manifest.Metadata = new Dictionary<string, string>
            {
                ["contentMetadata.extractionProcessed"] = "true",
            });

            await Pipeline.ExecuteExtractFileMetadataJobAsync();

            FileManifestMetadataState state = await Pipeline.GetFileManifestMetadataStateAsync(file.Id);
            Assert.That(state.Metadata![FileContentMetadataKeys.ExtractionVersion], Is.EqualTo(FileContentMetadataKeys.CurrentExtractionVersion));
            Assert.That(state.Metadata.Keys, Has.Some.StartsWith("image."));
        }
    }
}
