// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using static Cotton.Server.IntegrationTests.Helpers.PreviewFixtures;

namespace Cotton.Server.IntegrationTests
{
    public class PreviewMetadataExtractionTests : PreviewTestBase
    {
        [TestCase("hevc.mp4", "video/mp4", "hevc", "96", "48")]
        [TestCase("video-1.webm", "video/webm", "vp9", "64", "64")]
        public async Task MetadataExtraction_StoresVideoDimensions(string file, string contentType, string codec,
            string width, string height)
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            byte[] video = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", file));
            NodeFileManifestDto created = await Pipeline.UploadAndCreateFileAsync(root.Id, file, contentType, video);

            await Pipeline.ExecuteExtractFileMetadataJobAsync();
            Dictionary<string, string> metadata = (await Pipeline.GetFileManifestMetadataStateAsync(created.Id)).Metadata!;
            Assert.Multiple(() =>
            {
                Assert.That(metadata.GetValueOrDefault(FileContentMetadataKeys.MediaVideoCodec), Is.EqualTo(codec));
                Assert.That(metadata.GetValueOrDefault(FileContentMetadataKeys.MediaWidth), Is.EqualTo(width));
                Assert.That(metadata.GetValueOrDefault(FileContentMetadataKeys.MediaHeight), Is.EqualTo(height));
            });
        }

        [Test]
        public async Task MetadataExtraction_ImageFile_StoresManifestMetadataAndReturnsMergedDto()
        {
            string token = await Pipeline.LoginAsync();
            Pipeline.SetBearer(token);

            NodeDto root = await Pipeline.GetRootNodeAsync();
            byte[] sourceImage = CreateGradientPngBytes(width: 320, height: 240);

            NodeFileManifestDto original = await Pipeline.UploadAndCreateFileAsync(root.Id, "opaque-name", "application/octet-stream", sourceImage);
            NodeFileManifestDto createdFile = await Pipeline.UploadAndCreateFileAsync(root.Id, "photo.png", "image/png", sourceImage);
            Assert.That(createdFile.FileManifestId, Is.EqualTo(original.FileManifestId));
            await Pipeline.ExecuteExtractFileMetadataJobAsync();
            Assert.That((await Pipeline.GetFileManifestMetadataStateAsync(createdFile.Id)).Metadata, Does.ContainKey("image.width"));

            HttpResponseMessage response = await _client!.PostAsync($"/api/v1/files/{createdFile.Id}/metadata/extract", null);
            response.EnsureSuccessStatusCode();

            NodeFileManifestDto? extractedFile = await response.Content.ReadFromJsonAsync<NodeFileManifestDto>();
            Assert.That(extractedFile, Is.Not.Null);

            Assert.Multiple(() =>
            {
                Assert.That(extractedFile!.Metadata["image.width"], Is.EqualTo("320"));
                Assert.That(extractedFile.Metadata["image.height"], Is.EqualTo("240"));
            });

            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext dbContext = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            FileManifest manifest = await dbContext.NodeFiles
                .AsNoTracking()
                .Where(x => x.Id == createdFile.Id)
                .Select(x => x.FileManifest)
                .SingleAsync();

            Assert.Multiple(() =>
            {
                Assert.That(manifest.Metadata?["image.width"], Is.EqualTo("320"));
                Assert.That(manifest.Metadata?["image.height"], Is.EqualTo("240"));
            });
        }

        [TestCase("png")]
        [TestCase("jpg")]
        public async Task MetadataExtraction_TruncatedImage_RecordsVersionAndErrorOnce(string extension)
        {
            byte[] corruptImage = extension switch
            {
                "png" => CreateTruncatedPngBytes(),
                "jpg" => [0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x10, 0x45, 0x78, 0x69, 0x66, 0x00, 0x00],
                _ => throw new ArgumentOutOfRangeException(nameof(extension)),
            };

            string token = await Pipeline.LoginAsync();
            Pipeline.SetBearer(token);

            NodeDto root = await Pipeline.GetRootNodeAsync();
            NodeFileManifestDto createdFile = await Pipeline.UploadAndCreateFileAsync(
                root.Id,
                $"corrupt.{extension}",
                ResolveContentType($"corrupt.{extension}")!,
                corruptImage);
            await Pipeline.UpdateFileManifestAsync(createdFile.Id, manifest => manifest.Metadata = new()
            {
                ["custom.label"] = "Keep",
                ["image.width"] = "old",
            });
            NodeFileManifestDto healthy = await Pipeline.UploadAndCreateFileAsync(root.Id, "healthy.png", "image/png",
                CreateGradientPngBytes(32, 24));

            await Pipeline.ExecuteExtractFileMetadataJobAsync();

            FileManifestMetadataState processedState = await Pipeline.GetFileManifestMetadataStateAsync(createdFile.Id);
            Assert.That(processedState.Metadata, Is.Not.Null);
            Dictionary<string, string> processedMetadata = processedState.Metadata!;
            Assert.Multiple(() =>
            {
                Assert.That(FileContentMetadataDictionary.HasCurrentVersion(processedMetadata), Is.True);
                Assert.That(processedMetadata[FileContentMetadataKeys.ExtractionError], Is.EqualTo("Image metadata is truncated."));
                Assert.That(processedMetadata["custom.label"], Is.EqualTo("Keep"));
                Assert.That(processedMetadata, Does.Not.ContainKey("image.width"));
            });
            Assert.That((await Pipeline.GetFileManifestMetadataStateAsync(healthy.Id)).Metadata,
                Does.ContainKey(FileContentMetadataKeys.ImageWidth));

            await Pipeline.ExecuteExtractFileMetadataJobAsync();
            FileManifestMetadataState repeatedState = await Pipeline.GetFileManifestMetadataStateAsync(createdFile.Id);
            Assert.That(repeatedState.Metadata, Is.EquivalentTo(processedMetadata));
        }

        [Test]
        public async Task MetadataExtraction_PersistenceFailure_ReturnsServerErrorWithoutPhantomMetadata()
        {
            string token = await Pipeline.LoginAsync();
            Pipeline.SetBearer(token);

            NodeDto root = await Pipeline.GetRootNodeAsync();
            NodeFileManifestDto createdFile = await Pipeline.UploadAndCreateFileAsync(
                root.Id,
                "persistence-failure.png",
                "image/png",
                CreateGradientPngBytes(width: 32, height: 24));

            _metadataFailure.Enabled = true;
            try
            {
                HttpResponseMessage response = await _client!.PostAsync(
                    $"/api/v1/files/{createdFile.Id}/metadata/extract",
                    null);

                FileManifestMetadataState persistedState = await Pipeline.GetFileManifestMetadataStateAsync(createdFile.Id);
                Assert.Multiple(() =>
                {
                    Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
                    Assert.That(persistedState.Metadata, Is.Null);
                });
            }
            finally
            {
                _metadataFailure.Enabled = false;
            }
        }

        [Test]
        public async Task DatabaseIntegrity_ConcurrentSignedManifestWrites_RejectStaleSave()
        {
            string token = await Pipeline.LoginAsync();
            Pipeline.SetBearer(token);

            NodeDto root = await Pipeline.GetRootNodeAsync();
            byte[] content = Encoding.UTF8.GetBytes("concurrent integrity test");
            NodeFileManifestDto createdFile = await Pipeline.UploadAndCreateFileAsync(
                root.Id,
                "concurrent.txt",
                "text/plain",
                content);

            await using AsyncServiceScope previewScope = _factory!.Services.CreateAsyncScope();
            await using AsyncServiceScope hashScope = _factory.Services.CreateAsyncScope();
            CottonDbContext previewContext = previewScope.ServiceProvider.GetRequiredService<CottonDbContext>();
            CottonDbContext hashContext = hashScope.ServiceProvider.GetRequiredService<CottonDbContext>();

            FileManifest previewManifest = await PreviewTestPipeline.LoadFileManifestAsync(previewContext, createdFile.Id);
            FileManifest hashManifest = await PreviewTestPipeline.LoadFileManifestAsync(hashContext, createdFile.Id);
            byte[]? originalComputedHash = hashManifest.ComputedContentHash?.ToArray();

            byte[] previewHash = Hasher.HashData(Encoding.UTF8.GetBytes("preview"));
            byte[] computedHash = Hasher.HashData(Encoding.UTF8.GetBytes("computed"));
            previewManifest.SmallFilePreviewHash = previewHash;
            await previewContext.SaveChangesAsync();

            hashManifest.ComputedContentHash = computedHash;
            DbUpdateConcurrencyException? conflict = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
                async () => await hashContext.SaveChangesAsync());
            Assert.That(conflict, Is.Not.Null);

            await using AsyncServiceScope verificationScope = _factory.Services.CreateAsyncScope();
            CottonDbContext verificationContext = verificationScope.ServiceProvider.GetRequiredService<CottonDbContext>();
            FileManifest persistedManifest = await PreviewTestPipeline.LoadFileManifestAsync(verificationContext, createdFile.Id);
            IDatabaseIntegrityProtector protector = verificationScope.ServiceProvider.GetRequiredService<IDatabaseIntegrityProtector>();
            byte[]? persistedMac = verificationContext.Entry(persistedManifest)
                .Property<byte[]?>(DatabaseIntegrityColumns.MacProperty)
                .CurrentValue;

            Assert.Multiple(() =>
            {
                Assert.That(persistedManifest.SmallFilePreviewHash, Is.EqualTo(previewHash));
                Assert.That(persistedManifest.ComputedContentHash, Is.EqualTo(originalComputedHash));
                Assert.That(persistedMac, Is.Not.Null);
                Assert.That(
                    protector.Verify(persistedManifest, new FileManifestIntegrityDescriptor(), persistedMac!),
                    Is.True);
            });
        }

        [Test]
        public async Task MetadataExtraction_TaggedAudio_StoresTitleArtistAndAlbum()
        {
            const string title = "Pipeline title";
            const string artist = "Pipeline artist";
            const string album = "Pipeline album";
            string token = await Pipeline.LoginAsync();
            Pipeline.SetBearer(token);
            NodeDto root = await Pipeline.GetRootNodeAsync();
            byte[] audio = await CreateAudioBytesAsync(title, artist, album);
            NodeFileManifestDto createdFile = await Pipeline.UploadAndCreateFileAsync(
                root.Id,
                "tagged.mp3",
                "audio/mpeg",
                audio);

            using HttpResponseMessage response = await _client!.PostAsync(
                $"/api/v1/files/{createdFile.Id}/metadata/extract",
                null);
            response.EnsureSuccessStatusCode();

            NodeFileManifestDto? extractedFile = await response.Content.ReadFromJsonAsync<NodeFileManifestDto>();
            Assert.That(extractedFile, Is.Not.Null);
            FileManifestMetadataState persisted = await Pipeline.GetFileManifestMetadataStateAsync(createdFile.Id);
            Assert.Multiple(() =>
            {
                Assert.That(extractedFile!.Metadata[FileContentMetadataKeys.MediaTitle], Is.EqualTo(title));
                Assert.That(extractedFile.Metadata[FileContentMetadataKeys.MediaArtist], Is.EqualTo(artist));
                Assert.That(extractedFile.Metadata[FileContentMetadataKeys.MediaAlbum], Is.EqualTo(album));
                Assert.That(persisted.Metadata?[FileContentMetadataKeys.MediaTitle], Is.EqualTo(title));
                Assert.That(persisted.Metadata?[FileContentMetadataKeys.MediaArtist], Is.EqualTo(artist));
                Assert.That(persisted.Metadata?[FileContentMetadataKeys.MediaAlbum], Is.EqualTo(album));
            });
        }

        [Test]
        public async Task MetadataExtraction_ValidAudioWithoutTags_IsNotMarkedFailed()
        {
            string token = await Pipeline.LoginAsync();
            Pipeline.SetBearer(token);
            NodeDto root = await Pipeline.GetRootNodeAsync();
            byte[] audio = await CreateAudioBytesAsync();
            NodeFileManifestDto createdFile = await Pipeline.UploadAndCreateFileAsync(
                root.Id,
                "untagged.mp3",
                "audio/mpeg",
                audio);

            using HttpResponseMessage response = await _client!.PostAsync(
                $"/api/v1/files/{createdFile.Id}/metadata/extract",
                null);
            response.EnsureSuccessStatusCode();

            NodeFileManifestDto? extractedFile = await response.Content.ReadFromJsonAsync<NodeFileManifestDto>();
            Assert.That(extractedFile, Is.Not.Null);
            FileManifestMetadataState persisted = await Pipeline.GetFileManifestMetadataStateAsync(createdFile.Id);
            Assert.Multiple(() =>
            {
                Assert.That(extractedFile!.Metadata, Does.ContainKey(FileContentMetadataKeys.MediaAudioCodec));
                Assert.That(extractedFile.Metadata, Does.ContainKey(FileContentMetadataKeys.MediaDurationSeconds));
                Assert.That(extractedFile.Metadata, Does.Not.ContainKey(FileContentMetadataKeys.MediaTitle));
                Assert.That(persisted.Metadata, Does.ContainKey(FileContentMetadataKeys.MediaAudioCodec));
                Assert.That(persisted.Metadata, Does.ContainKey(FileContentMetadataKeys.MediaDurationSeconds));
            });
        }
    }
}
