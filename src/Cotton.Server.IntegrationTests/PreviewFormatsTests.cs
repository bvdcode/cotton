// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana;
using static Cotton.Server.IntegrationTests.Helpers.PreviewFixtures;

namespace Cotton.Server.IntegrationTests
{
    public class PreviewFormatsTests : PreviewTestBase
    {
        [TestCase("hls-huffyuv.avi")]
        [TestCase("hls-avc-aac.mkv")]
        public async Task PreviewPipeline_VideoPlaysBeforeThumbnailAndGeneratesWebp(string fileName)
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            byte[] content = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName));
            NodeFileManifestDto file = await Pipeline.UploadAndCreateFileAsync(root.Id, fileName, ResolveContentType(fileName)!, content);
            Assert.That(file.PreviewHashEncryptedHex, Is.Null.Or.Empty);
            Assert.That(file.RequiresVideoTranscoding, Is.True);

            string master = await _client!.GetStringAsync(await GetMasterUrlAsync(file.Id));
            string playlist = await _client.GetStringAsync(FirstMediaUrl(master));
            using MemoryStream segment = new(await _client.GetByteArrayAsync(FirstMediaUrl(playlist)));
            VisualExportResult frame = await MediaFile.ExtractFrameAsync(segment, Stream.Null);
            Assert.That(frame.Width, Is.Positive);

            await Pipeline.ExecuteGeneratePreviewJobAsync();
            FileManifestPreviewState manifest = await Pipeline.GetFileManifestByNodeFileIdAsync(file.Id);
            Assert.That(manifest.PreviewGenerationError, Is.Null);
            Assert.That(manifest.SmallFilePreviewHash, Is.Not.Null);
            AssertWebpSignature(await Pipeline.ReadPreviewBlobAsync(manifest.SmallFilePreviewHash!));
            NodeFileManifestDto updated = await Pipeline.GetNodeFileAsync(root.Id, fileName);
            Assert.That(updated.PreviewHashEncryptedHex, Is.Not.Null.And.Not.Empty);
            Assert.That(updated.RequiresVideoTranscoding, Is.True);

            static string FirstMediaUrl(string text) =>
                text.Split('\n').First(line => line.StartsWith("/api/", StringComparison.Ordinal));
        }

        [TestCase(4)]
        [TestCase(5)]
        public async Task TruncatedMatroska_RejectsPlaybackAndRecordsMetadataError(int length)
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            byte[] content = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-avc-aac.mkv"));
            NodeFileManifestDto file = await Pipeline.UploadAndCreateFileAsync(root.Id, "truncated.mkv", "video/x-matroska", content[..length]);

            using HttpResponseMessage response = await _client!.GetAsync(await GetMasterUrlAsync(file.Id));
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            await Pipeline.ExecuteExtractFileMetadataJobAsync();
            Dictionary<string, string> metadata = (await Pipeline.GetFileManifestMetadataStateAsync(file.Id)).Metadata!;
            Assert.That(FileContentMetadataDictionary.HasCurrentVersion(metadata), Is.True);
            Assert.That(metadata, Does.ContainKey(FileContentMetadataKeys.ExtractionError));
        }

        private async Task<string> GetMasterUrlAsync(Guid fileId)
        {
            using HttpResponseMessage issued = await _client!.PostAsync($"/api/v1/files/{fileId}/download-token", null);
            issued.EnsureSuccessStatusCode();
            string link = (await issued.Content.ReadAsStringAsync()).Trim('"');
            return link.Replace("/download?", "/hls/master.m3u8?", StringComparison.Ordinal);
        }

        [Test]
        public async Task PreviewPipeline_PdfFile_GeneratesSmallPreviewOnly_AndReturnsWebpFromEndpoint()
        {
            string token = await Pipeline.LoginAsync();
            Pipeline.SetBearer(token);

            NodeDto root = await Pipeline.GetRootNodeAsync();
            byte[] pdfBytes = CreateSinglePagePdfBytes("Preview PDF E2E");

            NodeFileManifestDto createdFile = await Pipeline.UploadAndCreateFileAsync(root.Id, "document.pdf", "application/pdf", pdfBytes);

            await Pipeline.ExecuteGeneratePreviewJobAsync();

            FileManifestPreviewState manifest = await Pipeline.GetFileManifestByNodeFileIdAsync(createdFile.Id);

            Assert.Multiple(() =>
            {
                Assert.That(manifest.SmallFilePreviewHash, Is.Not.Null);
                Assert.That(manifest.SmallFilePreviewHashEncrypted, Is.Not.Null);
                Assert.That(manifest.LargeFilePreviewHash, Is.Null);
                Assert.That(manifest.PreviewGenerationError, Is.Null);
            });

            byte[] smallPreview = await Pipeline.ReadPreviewBlobAsync(manifest.SmallFilePreviewHash!);
            AssertWebpSignature(smallPreview);

            var (width, height) = GetImageSize(smallPreview);
            Assert.That(Math.Max(width, height), Is.LessThanOrEqualTo(PreviewGeneratorProvider.DefaultSmallPreviewSize));

            HttpResponseMessage response = await _client!.GetAsync($"{PreviewRouteBase}/{PreviewTestPipeline.GetPreviewHashEncryptedHex(manifest.Id, manifest.SmallFilePreviewHashEncrypted)}");
            response.EnsureSuccessStatusCode();
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/webp"));
        }

        [Test]
        public async Task PreviewPipeline_UnsupportedType_DoesNotGeneratePreview()
        {
            string token = await Pipeline.LoginAsync();
            Pipeline.SetBearer(token);

            NodeDto root = await Pipeline.GetRootNodeAsync();
            byte[] bytes = Encoding.UTF8.GetBytes("raw bytes that should not get preview");

            NodeFileManifestDto createdFile = await Pipeline.UploadAndCreateFileAsync(root.Id, "raw.bin", "application/octet-stream", bytes);

            await Pipeline.ExecuteGeneratePreviewJobAsync();

            FileManifestPreviewState manifest = await Pipeline.GetFileManifestByNodeFileIdAsync(createdFile.Id);
            Assert.Multiple(() =>
            {
                Assert.That(manifest.SmallFilePreviewHash, Is.Null);
                Assert.That(manifest.SmallFilePreviewHashEncrypted, Is.Null);
                Assert.That(manifest.LargeFilePreviewHash, Is.Null);
                Assert.That(manifest.PreviewGenerationError, Is.Not.Null);
            });

            NodeFileManifestDto listedFile = await Pipeline.GetNodeFileAsync(root.Id, "raw.bin");
            Assert.That(listedFile.PreviewHashEncryptedHex, Is.Null);
            Assert.That(await Pipeline.GetPendingPreviewIdsAsync(), Does.Not.Contain(createdFile.FileManifestId));
        }

        [Test]
        public async Task PreviewPipeline_ExternalFixtures_GeneratesPreviewsForAllProvidedFiles_WhenDirectoryConfigured()
        {
            string fixturesDir = ResolveExternalFixturesDir();
            Directory.CreateDirectory(fixturesDir);
            EnsureDefaultFixturesExist(fixturesDir);

            string[] files = [.. Directory
                .GetFiles(fixturesDir)
                .Where(filePath => ResolveContentType(filePath) is not null)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)];

            if (files.Length == 0)
            {
                Assert.Fail($"No supported preview fixtures found in '{fixturesDir}'.");
            }

            string token = await Pipeline.LoginAsync();
            Pipeline.SetBearer(token);

            NodeDto root = await Pipeline.GetRootNodeAsync();
            List<FixtureUpload> uploads = [];

            foreach (string filePath in files)
            {
                string fileName = Path.GetFileName(filePath);
                string contentType = ResolveContentType(filePath)!;

                byte[] source = await File.ReadAllBytesAsync(filePath);
                NodeFileManifestDto createdFile = await Pipeline.UploadAndCreateFileAsync(root.Id, fileName, contentType, source);

                uploads.Add(new FixtureUpload(
                    NodeFileId: createdFile.Id,
                    FileName: fileName,
                    ContentType: contentType,
                    SourceLength: source.Length,
                    ExpectLargePreview: ExpectsLargePreview(contentType)));
            }

            await Pipeline.ExecuteGeneratePreviewJobAsync();

            foreach (FixtureUpload upload in uploads)
            {
                FileManifestPreviewState manifest = await Pipeline.GetFileManifestByNodeFileIdAsync(upload.NodeFileId);

                Assert.Multiple(() =>
                {
                    Assert.That(manifest.PreviewGenerationError, Is.Null, $"Preview generation failed for fixture {upload.FileName}");
                    Assert.That(manifest.SmallFilePreviewHash, Is.Not.Null, $"Small preview was not generated for fixture {upload.FileName}");
                });

                if (upload.ExpectLargePreview)
                {
                    Assert.That(manifest.LargeFilePreviewHash, Is.Not.Null, $"Large preview expected but missing for fixture {upload.FileName}");
                }
                else
                {
                    Assert.That(manifest.LargeFilePreviewHash, Is.Null, $"Large preview is not expected for fixture {upload.FileName}");
                }

                byte[] smallPreview = await Pipeline.ReadPreviewBlobAsync(manifest.SmallFilePreviewHash!);
                AssertWebpSignature(smallPreview);
                var (smallWidth, smallHeight) = GetImageSize(smallPreview);
                Assert.That(Math.Max(smallWidth, smallHeight), Is.LessThanOrEqualTo(PreviewGeneratorProvider.DefaultSmallPreviewSize));

                if (manifest.LargeFilePreviewHash is not null)
                {
                    byte[] largePreview = await Pipeline.ReadPreviewBlobAsync(manifest.LargeFilePreviewHash);
                    AssertWebpSignature(largePreview);

                    var (largeWidth, largeHeight) = GetImageSize(largePreview);
                    Assert.That(Math.Max(largeWidth, largeHeight), Is.LessThanOrEqualTo(PreviewGeneratorProvider.DefaultLargePreviewSize));
                    Assert.That(largeWidth * largeHeight, Is.GreaterThanOrEqualTo(smallWidth * smallHeight));
                    Assert.That(largePreview.Length, Is.GreaterThan(0));
                }

                NodeFileManifestDto listedFile = await Pipeline.GetNodeFileAsync(root.Id, upload.FileName);
                Assert.That(listedFile.PreviewHashEncryptedHex, Is.EqualTo(PreviewTestPipeline.GetPreviewHashEncryptedHex(manifest.Id, manifest.SmallFilePreviewHashEncrypted)));

                HttpResponseMessage response = await _client!.GetAsync($"{PreviewRouteBase}/{listedFile.PreviewHashEncryptedHex}");
                response.EnsureSuccessStatusCode();
                Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/webp"));
            }
        }
    }
}
