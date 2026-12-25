// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Models.Requests;

namespace Cotton.Server.IntegrationTests
{
    public class MergeDuplicateFilesTests : MoveEndpointTestBase
    {
        [Test]
        public async Task Merge_FullBatch_RecordsAllDeletionsAndKeepsDestinationIntact()
        {
            (NodeDto source, NodeDto target) = await CreateFoldersAsync();
            MergeDuplicateFileDto first = await CreatePairAsync(source, target, "first.txt");
            List<MergeDuplicateFileDto> pairs = [first];
            using (IServiceScope scope = _factory!.Services.CreateScope())
            {
                CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
                NodeFile seed = await db.NodeFiles.SingleAsync(file => file.Id == first.SourceId);
                Node sourceFolder = await db.Nodes.SingleAsync(node => node.Id == source.Id);
                Node targetFolder = await db.Nodes.SingleAsync(node => node.Id == target.Id);
                for (int i = 1; i < 1000; i++)
                {
                    NodeFile file = seed.CopyTo(sourceFolder, $"book-{i}.txt");
                    NodeFile existing = seed.CopyTo(targetFolder, file.Name);
                    db.NodeFiles.AddRange(file, existing);
                    pairs.Add(new(file.Id, existing.Id, file.FileManifestId));
                }
                await db.SaveChangesAsync();
            }

            Stopwatch timer = Stopwatch.StartNew();
            int count = await MergeAsync(source, target, true, [.. pairs]);
            timer.Stop();
            TestContext.Out.WriteLine($"Merged {count} duplicates in {timer.ElapsedMilliseconds} ms.");

            Assert.That(count, Is.EqualTo(pairs.Count));
            Assert.That(await DbContext.NodeFiles.AnyAsync(f => f.NodeId == source.Id), Is.False);
            Assert.That(await DbContext.NodeFiles.CountAsync(f => f.NodeId == target.Id), Is.EqualTo(count));
            Assert.That(await DbContext.SyncChanges.CountAsync(change => change.Kind == SyncChangeKind.FileDeleted
                && change.ParentNodeId == source.Id), Is.EqualTo(count));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task Merge_IdenticalFiles_PreservesDestinationWithoutTrash(bool move)
        {
            (NodeDto source, NodeDto target) = await CreateFoldersAsync();
            MergeDuplicateFileDto first = await CreatePairAsync(source, target, "book.txt");
            MergeDuplicateFileDto second = await CreatePairAsync(source, target, "notes.txt");
            using HttpResponseMessage share = await _client!.GetAsync($"/api/v1/files/{first.TargetId}/download-link");
            share.EnsureSuccessStatusCode();

            int count = await MergeAsync(source, target, move, first, second);

            Assert.That(count, Is.EqualTo(2));
            Assert.That((await GetChildrenAsync(source.Id)).Files.Count(), Is.EqualTo(move ? 0 : 2));
            Assert.That((await GetChildrenAsync(target.Id)).Files.Select(x => x.Id),
                Is.EquivalentTo(new[] { first.TargetId, second.TargetId }));
            Assert.That(await _client.GetStringAsync($"/api/v1/files/{first.TargetId}/content"), Is.EqualTo("book.txt"));
            Assert.That(await DbContext.DownloadTokens.AnyAsync(t => t.NodeFileId == first.TargetId), Is.True);
            Assert.That(await DbContext.NodeFiles.AnyAsync(f => f.Node.Type == NodeType.Trash), Is.False);
            Assert.That(await DbContext.SyncChanges.CountAsync(x => x.Kind == SyncChangeKind.FileDeleted
                && x.ParentNodeId == source.Id), Is.EqualTo(move ? 2 : 0));
        }

        [Test]
        public async Task Merge_SameSizeDifferentContent_RequiresExplicitReplacementAndKeepsOldFileInTrash()
        {
            (NodeDto source, NodeDto target) = await CreateFoldersAsync();
            NodeFileManifestDto file = await CreateFileAsync(source.Id, "book.txt", "new");
            NodeFileManifestDto existing = await CreateFileAsync(target.Id, file.Name, "old");
            MergeDuplicateFileDto pair = new(file.Id, existing.Id, file.FileManifestId);

            Assert.That(await MergeAsync(source, target, true, pair), Is.Zero);
            using HttpResponseMessage conflict = await MoveFileAsync(file.Id, target.Id);
            await AssertConflictKindAsync(conflict, RestoreConflictKind.File);
            using HttpResponseMessage replace = await MoveFileAsync(file.Id,
                new MoveFileRequestDto { ParentId = target.Id, Overwrite = true });
            replace.EnsureSuccessStatusCode();
            Assert.That((await GetChildrenAsync(target.Id)).Files.Single().Id, Is.EqualTo(file.Id));
            Assert.That(await DbContext.NodeFiles.AnyAsync(f => f.Id == existing.Id
                && f.FileManifestId == existing.FileManifestId && f.Node.Type == NodeType.Trash), Is.True);
        }

        [Test]
        public async Task Merge_MetadataConflict_StopsBeforeConflictAndPreservesRemainingFiles()
        {
            (NodeDto source, NodeDto target) = await CreateFoldersAsync();
            MergeDuplicateFileDto first = await CreatePairAsync(source, target, "first.txt");
            MergeDuplicateFileDto conflict = await CreatePairAsync(source, target, "conflict.txt");
            MergeDuplicateFileDto later = await CreatePairAsync(source, target, "later.txt");
            using HttpResponseMessage metadata = await _client!.PatchAsJsonAsync(
                $"/api/v1/files/{conflict.SourceId}/metadata", new { description = "preserve" });
            metadata.EnsureSuccessStatusCode();

            Assert.That(await MergeAsync(source, target, true, first, conflict, later), Is.EqualTo(1));
            Assert.That((await GetChildrenAsync(source.Id)).Files.Select(file => file.Name),
                Is.EquivalentTo(new[] { "conflict.txt", "later.txt" }));
        }

        [Test]
        public async Task Merge_LinkedSource_KeepsLinkAndBothFiles()
        {
            (NodeDto source, NodeDto target) = await CreateFoldersAsync();
            MergeDuplicateFileDto pair = await CreatePairAsync(source, target, "book.txt");
            using HttpResponseMessage share = await _client!.GetAsync($"/api/v1/files/{pair.SourceId}/download-link");
            share.EnsureSuccessStatusCode();

            Assert.That(await MergeAsync(source, target, true, pair), Is.Zero);
            Assert.That(await DbContext.DownloadTokens.AnyAsync(t => t.NodeFileId == pair.SourceId), Is.True);
            Assert.That((await GetChildrenAsync(source.Id)).Files.Single().Id, Is.EqualTo(pair.SourceId));
            Assert.That((await GetChildrenAsync(target.Id)).Files.Single().Id, Is.EqualTo(pair.TargetId));
        }

        [Test]
        public async Task Merge_SourceWithVersions_KeepsHistory()
        {
            (NodeDto source, NodeDto target) = await CreateFoldersAsync();
            NodeFileManifestDto file = await CreateFileAsync(source.Id, "book.txt", "previous");
            NodeFileManifestDto existing = await CreateFileAsync(target.Id, file.Name, "current");
            string hash = await UploadChunkViaClientAsync(_client!, "current");
            using HttpResponseMessage update = await _client!.PatchAsJsonAsync(
                $"/api/v1/files/{file.Id}/update-content", new CreateFileFromChunksRequestDto
                {
                    ChunkHashes = [hash], Hash = hash, Name = file.Name, ContentType = "text/plain", NodeId = source.Id,
                });
            update.EnsureSuccessStatusCode();
            NodeFileManifestDto current = (await GetChildrenAsync(source.Id)).Files.Single();
            Assert.That(current.FileManifestId, Is.EqualTo(existing.FileManifestId));
            MergeDuplicateFileDto pair = new(current.Id, existing.Id, current.FileManifestId);

            Assert.That(await MergeAsync(source, target, true, pair), Is.Zero);
            Assert.That(await DbContext.NodeFiles.CountAsync(f => f.OriginalNodeFileId == file.Id), Is.EqualTo(2));
        }

        [Test]
        public async Task Merge_StaleOrMismatchedSelection_CannotRemoveSource()
        {
            (NodeDto source, NodeDto target) = await CreateFoldersAsync();
            MergeDuplicateFileDto pair = await CreatePairAsync(source, target, "book.txt");
            NodeFileManifestDto other = await CreateFileAsync(target.Id, "other.txt", "book.txt");

            Assert.That(await MergeAsync(source, target, true, pair with { FileManifestId = Guid.NewGuid() }), Is.Zero);
            Assert.That(await MergeAsync(source, target, true, pair with { TargetId = other.Id }), Is.Zero);
            Assert.That(await MergeAsync(target, source, true, pair), Is.Zero);
            Assert.That((await GetChildrenAsync(source.Id)).Files.Single().Id, Is.EqualTo(pair.SourceId));
        }

        private async Task<(NodeDto Source, NodeDto Target)> CreateFoldersAsync()
        {
            await AuthenticateAsync();
            NodeDto root = await GetRootAsync();
            return (await CreateFolderAsync(root.Id, "source"), await CreateFolderAsync(root.Id, "target"));
        }

        private async Task<MergeDuplicateFileDto> CreatePairAsync(NodeDto source, NodeDto target, string name)
        {
            NodeFileManifestDto file = await CreateFileAsync(source.Id, name, name);
            NodeFileManifestDto existing = await CreateFileAsync(target.Id, name, name);
            Assert.That(existing.FileManifestId, Is.EqualTo(file.FileManifestId).And.Not.EqualTo(Guid.Empty));
            return new(file.Id, existing.Id, file.FileManifestId);
        }

        private async Task<int> MergeAsync(NodeDto source, NodeDto target, bool move, params MergeDuplicateFileDto[] files)
        {
            using HttpResponseMessage response = await _client!.PostAsJsonAsync("/api/v1/files/merge-duplicates",
                new MergeDuplicateFilesRequestDto(source.Id, target.Id, files, move));
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<int>();
        }
    }
}
