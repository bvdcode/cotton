// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Services.Previews;

using static Cotton.Server.IntegrationTests.Helpers.PreviewFixtures;

namespace Cotton.Server.IntegrationTests
{
    public class PreviewQueueTests : PreviewTestBase
    {
        [Test]
        public async Task PreviewQueue_ExcludesKnownItemsBeforeApplyingLimit()
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            NodeFileManifestDto older = await Pipeline.UploadAndCreateFileAsync(root.Id, "older.txt", "text/plain", Encoding.UTF8.GetBytes("older"));
            NodeFileManifestDto newer = await Pipeline.UploadAndCreateFileAsync(root.Id, "newer.txt", "text/plain", Encoding.UTF8.GetBytes("newer"));

            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext dbContext = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            HashSet<Guid> known = [newer.FileManifestId];
            List<Guid> result = await PreviewQueueLoader.LoadNextIdsAsync(dbContext, 1, known, CancellationToken.None);

            Assert.That(result, Is.EqualTo(new[] { older.FileManifestId }));
            Assert.That(dbContext.ChangeTracker.Entries(), Is.Empty);
        }

        [Test]
        public async Task PreviewQueue_ContinuesThroughMultipleBatches()
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            NodeFileManifestDto original = await Pipeline.UploadAndCreateFileAsync(root.Id, "opaque", "application/octet-stream", "Original content"u8.ToArray());
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext dbContext = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            NodeFile source = await dbContext.NodeFiles.SingleAsync(file => file.Id == original.Id);
            for (int index = 0; index < 100; index++)
            {
                NodeFile file = new()
                {
                    NodeId = source.NodeId,
                    OwnerId = source.OwnerId,
                    FileManifest = new FileManifest
                    {
                        ProposedContentHash = Hasher.HashData(Encoding.UTF8.GetBytes($"Queued content {index}")),
                        ContentType = string.Empty,
                        SizeBytes = 1,
                    },
                };
                file.SetName($"opaque-{index}");
                dbContext.NodeFiles.Add(file);
            }
            await dbContext.SaveChangesAsync();
            dbContext.ChangeTracker.Clear();
            PerfTracker perf = ActivatorUtilities.CreateInstance<PerfTracker>(scope.ServiceProvider);
            GeneratePreviewJob job = ActivatorUtilities.CreateInstance<GeneratePreviewJob>(scope.ServiceProvider, perf);

            await job.Execute(null!);

            Assert.That(dbContext.ChangeTracker.Entries(), Is.Empty);
            Assert.That(await dbContext.FileManifests.CountAsync(manifest =>
                manifest.PreviewGeneratorVersion == PreviewGeneratorProvider.FailedAttemptVersion
                    && manifest.PreviewGenerationError != null), Is.EqualTo(101));
        }

        [Test]
        public async Task PreviewQueue_EscapesNullCharactersInErrorsAndContinues()
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            NodeFileManifestDto next = await Pipeline.UploadAndCreateFileAsync(
                root.Id, "photo.png", "image/png", CreateGradientPngBytes(48, 32));
            NodeFileManifestDto invalid = await Pipeline.UploadAndCreateFileAsync(
                root.Id, "invalid.mp4", "video/mp4", "Invalid video content"u8.ToArray());

            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CallbackStoragePipeline storage = new(scope.ServiceProvider.GetRequiredService<IStoragePipeline>(),
                read => read == 1 ? throw new InvalidDataException("Invalid box 'a\0\0b'.") : Task.CompletedTask);

            await PreviewTestPipeline.ExecutePreviewWithStorageAsync(scope.ServiceProvider, storage);

            FileManifestPreviewState failed = await Pipeline.GetFileManifestByNodeFileIdAsync(invalid.Id);
            FileManifestPreviewState generated = await Pipeline.GetFileManifestByNodeFileIdAsync(next.Id);
            Assert.Multiple(() =>
            {
                Assert.That(failed.PreviewGenerationError, Does.Contain(@"Invalid box 'a\0\0b'."));
                Assert.That(generated.PreviewGenerationError, Is.Null);
                Assert.That(generated.SmallFilePreviewHash, Is.Not.Null);
            });
        }

        [Test]
        public async Task PreviewQueue_SupportedAlias_IgnoresClientEncryptionMetadata()
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            byte[] bytes = CreateGradientPngBytes(48, 32);
            NodeFileManifestDto opaque = await Pipeline.UploadAndCreateFileAsync(root.Id, "opaque", "image/png", bytes);
            NodeFileManifestDto alias = await Pipeline.UploadAndCreateFileAsync(root.Id, "photo.png", "image/png", bytes);
            await using (AsyncServiceScope scope = _factory!.Services.CreateAsyncScope())
            {
                CottonDbContext dbContext = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
                NodeFile file = await dbContext.NodeFiles.SingleAsync(file => file.Id == alias.Id);
                file.Metadata = new Dictionary<string, string> { ["isClientEncrypted"] = "true" };
                await dbContext.SaveChangesAsync();
            }

            await Pipeline.ExecuteGeneratePreviewJobAsync();

            FileManifestPreviewState result = await Pipeline.GetFileManifestByNodeFileIdAsync(opaque.Id);
            Assert.Multiple(() =>
            {
                Assert.That(result.SmallFilePreviewHash, Is.Not.Null);
                Assert.That(result.PreviewGenerationError, Is.Null);
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task PreviewQueue_UnsupportedType_SkipsContentWithoutInspectingMetadata(bool markedEncrypted)
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            NodeFileManifestDto uploaded = await Pipeline.UploadAndCreateFileAsync(
                root.Id, Guid.NewGuid().ToString(), "application/octet-stream", "Opaque content"u8.ToArray());
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext dbContext = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            NodeFile file = await dbContext.NodeFiles.SingleAsync(file => file.Id == uploaded.Id);
            if (markedEncrypted)
            {
                file.Metadata = new Dictionary<string, string> { ["isClientEncrypted"] = "true" };
                await dbContext.SaveChangesAsync();
            }
            Assert.That(file.ContentType, Is.EqualTo("application/octet-stream"));
            dbContext.ChangeTracker.Clear();
            CallbackStoragePipeline storage = new(scope.ServiceProvider.GetRequiredService<IStoragePipeline>(),
                _ => throw new InvalidOperationException("Unsupported content must not be read."));

            await PreviewTestPipeline.ExecutePreviewWithStorageAsync(scope.ServiceProvider, storage);
            await PreviewTestPipeline.ExecutePreviewWithStorageAsync(scope.ServiceProvider, storage);

            FileManifestPreviewState result = await Pipeline.GetFileManifestByNodeFileIdAsync(uploaded.Id);
            Assert.Multiple(() =>
            {
                Assert.That(storage.ReadCount, Is.Zero);
                Assert.That(storage.WriteCount, Is.Zero);
                Assert.That(result.SmallFilePreviewHash, Is.Null);
                Assert.That(result.PreviewGenerationError, Is.EqualTo("No preview generator matches the file names."));
            });
            Assert.That(await Pipeline.GetPendingPreviewIdsAsync(), Does.Not.Contain(uploaded.FileManifestId));
        }

        [Test]
        public async Task PreviewRenderer_Cancellation_DoesNotRecordFailure()
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            NodeFileManifestDto file = await Pipeline.UploadAndCreateFileAsync(root.Id, "cancel.txt", "text/plain", Encoding.UTF8.GetBytes("cancelled"));
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext dbContext = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            FileManifest manifest = (await PreviewQueueLoader.LoadItemAsync(dbContext, file.FileManifestId, CancellationToken.None))!;
            FilePreviewRenderer renderer = scope.ServiceProvider.GetRequiredService<FilePreviewRenderer>();
            using CancellationTokenSource cancellation = new CancellationTokenSource();
            await cancellation.CancelAsync();

            await Assert.ThrowsAsync<OperationCanceledException>(() => renderer.RenderAsync(manifest, cancellation.Token));
            Assert.That(manifest.PreviewGenerationError, Is.Null);
        }

        [Test]
        public async Task PreviewQueue_OutOfMemory_DoesNotRecordPermanentFailure()
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            NodeFileManifestDto file = await Pipeline.UploadAndCreateFileAsync(
                root.Id, "photo.png", "image/png", CreateGradientPngBytes(48, 32));

            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext dbContext = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            CallbackStoragePipeline storage = new(scope.ServiceProvider.GetRequiredService<IStoragePipeline>(),
                _ => throw new OutOfMemoryException());

            await Assert.ThrowsAsync<OutOfMemoryException>(() => PreviewTestPipeline.ExecutePreviewWithStorageAsync(scope.ServiceProvider, storage));
            dbContext.ChangeTracker.Clear();
            FileManifest manifest = await PreviewTestPipeline.LoadFileManifestAsync(dbContext, file.Id);
            Assert.That(manifest.PreviewGenerationError, Is.Null);
            Assert.That(await PreviewQueueLoader.LoadNextIdsAsync(dbContext, 10, new HashSet<Guid>(), CancellationToken.None),
                Does.Contain(file.FileManifestId));

            await Pipeline.ExecuteGeneratePreviewJobAsync();
            Assert.That((await Pipeline.GetFileManifestByNodeFileIdAsync(file.Id)).SmallFilePreviewHash, Is.Not.Null);
        }

        [Test]
        public async Task PreviewQueue_OutOfMemoryDuringStorage_DoesNotRecordPermanentFailure()
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            NodeFileManifestDto file = await Pipeline.UploadAndCreateFileAsync(
                root.Id, "photo.png", "image/png", CreateGradientPngBytes(48, 32));

            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext dbContext = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            CallbackStoragePipeline storage = new(scope.ServiceProvider.GetRequiredService<IStoragePipeline>(),
                _ => Task.CompletedTask, _ => throw new OutOfMemoryException());

            await Assert.ThrowsAsync<OutOfMemoryException>(() => PreviewTestPipeline.ExecutePreviewWithStorageAsync(scope.ServiceProvider, storage));
            dbContext.ChangeTracker.Clear();
            FileManifest manifest = await PreviewTestPipeline.LoadFileManifestAsync(dbContext, file.Id);
            Assert.That(manifest.PreviewGenerationError, Is.Null);
            Assert.That(manifest.SmallFilePreviewHash, Is.Null);
            Assert.That(await PreviewQueueLoader.LoadNextIdsAsync(dbContext, 10, new HashSet<Guid>(), CancellationToken.None),
                Does.Contain(file.FileManifestId));
        }

        [Test]
        public async Task PreviewQueue_PreviousOutOfMemoryFailure_IsRetried()
        {
            Pipeline.SetBearer(await Pipeline.LoginAsync());
            NodeDto root = await Pipeline.GetRootNodeAsync();
            NodeFileManifestDto file = await Pipeline.UploadAndCreateFileAsync(
                root.Id, "photo.png", "image/png", CreateGradientPngBytes(48, 32));

            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext dbContext = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            FileManifest manifest = await PreviewTestPipeline.LoadFileManifestAsync(dbContext, file.Id);
            manifest.PreviewGenerationError =
                "All matching preview generators failed. (Exception of type 'System.OutOfMemoryException' was thrown.)";
            manifest.PreviewGeneratorVersion = PreviewGeneratorProvider.FailedAttemptVersion;
            await dbContext.SaveChangesAsync();
            dbContext.ChangeTracker.Clear();

            Assert.That(await PreviewQueueLoader.LoadNextIdsAsync(dbContext, 10, new HashSet<Guid>(), CancellationToken.None),
                Does.Contain(file.FileManifestId));

            await Pipeline.ExecuteGeneratePreviewJobAsync();
            FileManifestPreviewState result = await Pipeline.GetFileManifestByNodeFileIdAsync(file.Id);
            Assert.That(result.PreviewGenerationError, Is.Null);
            Assert.That(result.SmallFilePreviewHash, Is.Not.Null);
        }
    }
}
