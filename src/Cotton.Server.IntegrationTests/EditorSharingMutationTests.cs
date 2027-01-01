// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.Net;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Server.IntegrationTests.Abstractions;
using Cotton.Server.Models.Dto;
using Cotton.Server.Models.Requests;

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public class EditorSharingMutationTests : UserAccessTestBase
    {
        [Test]
        public async Task EditorCanCreateUpdateCopyAndTrashInSharedFolder()
        {
            Guid ownerId = await CreateMemberAsync("editor-mutation-owner");
            await SignInAsync("editor-mutation-owner");
            NodeDto ownerRoot = await GetRootAsync();
            NodeDto shared = await CreateFolderAsync(ownerRoot.Id, "shared");
            await CreateMemberAsync("editor-mutation-recipient");
            await SignInAsync("editor-mutation-owner");

            await GrantAsync(shared.Id, "editor-mutation-recipient", NodeUserSharePermission.Editor);

            await SignInAsync("editor-mutation-recipient");
            using HttpResponseMessage folderResponse = await _client.PutAsJsonAsync(
                "/api/v1/layouts/nodes",
                new CreateNodeRequestDto { ParentId = shared.Id, Name = "child" });
            folderResponse.EnsureSuccessStatusCode();
            NodeDto child = (await folderResponse.Content.ReadFromJsonAsync<NodeDto>())!;

            NodeFileManifestDto file = await UploadTextFileAsync(shared, "editor.txt", "before");
            using HttpResponseMessage rename = await _client.PatchAsJsonAsync(
                $"/api/v1/files/{file.Id}/rename", new { name = "renamed.txt" });
            rename.EnsureSuccessStatusCode();
            using HttpResponseMessage metadata = await _client.PatchAsJsonAsync(
                $"/api/v1/files/{file.Id}/metadata", new Dictionary<string, string?> { ["source"] = "editor" });
            metadata.EnsureSuccessStatusCode();

            NodeDto ownSource = await CreateFolderAsync((await GetRootAsync()).Id, "own-source");
            NodeFileManifestDto source = await UploadTextFileAsync(ownSource, "copy.txt", "copy");
            using HttpResponseMessage copy = await _client.PostAsJsonAsync(
                $"/api/v1/files/{source.Id}/copy", new { parentId = shared.Id });
            copy.EnsureSuccessStatusCode();

            using HttpResponseMessage delete = await _client.DeleteAsync($"/api/v1/files/{file.Id}");
            Assert.That(delete.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

            NodeFileManifestDto copiedDto = (await copy.Content.ReadFromJsonAsync<NodeFileManifestDto>())!;
            await using CottonDbContext database = CreateIsolatedDbContext();
            NodeFile copied = await database.NodeFiles.AsNoTracking()
                .SingleAsync(item => item.Id == copiedDto.Id);
            Assert.Multiple(() =>
            {
                Assert.That(copied.OwnerId, Is.EqualTo(ownerId));
                Assert.That(child.ParentId, Is.EqualTo(shared.Id));
            });
        }

        [Test]
        public async Task EditorCannotReuseOwnersPrivateChunksForSharedUploads()
        {
            await CreateMemberAsync("editor-hash-owner");
            await SignInAsync("editor-hash-owner");
            NodeDto ownerRoot = await GetRootAsync();
            NodeDto privateFolder = await CreateFolderAsync(ownerRoot.Id, "private");
            NodeFileManifestDto privateFile = await UploadTextFileAsync(privateFolder, "private.txt", "private-content");
            NodeDto shared = await CreateFolderAsync(ownerRoot.Id, "shared");
            NodeFileManifestDto sharedFile = await UploadTextFileAsync(shared, "shared.txt", "shared-content");
            await CreateMemberAsync("editor-hash-recipient");
            await SignInAsync("editor-hash-owner");

            await using CottonDbContext database = CreateIsolatedDbContext();
            var privateHashes = await database.NodeFiles
                .Where(file => file.Id == privateFile.Id)
                .Select(file => new
                {
                    Hash = file.FileManifest.ProposedContentHash,
                    Chunk = file.FileManifest.FileManifestChunks.OrderBy(item => item.ChunkOrder).First().ChunkHash,
                })
                .SingleAsync();
            string hash = Hasher.ToHexStringHash(privateHashes.Hash);
            string chunkHash = Hasher.ToHexStringHash(privateHashes.Chunk);

            await GrantAsync(shared.Id, "editor-hash-recipient", NodeUserSharePermission.Editor);

            await SignInAsync("editor-hash-recipient");
            using HttpResponseMessage create = await _client.PostAsJsonAsync(
                "/api/v1/files/from-chunks",
                new
                {
                    nodeId = shared.Id,
                    name = "stolen.txt",
                    contentType = "text/plain",
                    hash,
                    chunkHashes = new[] { chunkHash },
                });
            using HttpResponseMessage update = await _client.PatchAsJsonAsync(
                $"/api/v1/files/{sharedFile.Id}/update-content",
                new
                {
                    name = sharedFile.Name,
                    contentType = "text/plain",
                    hash,
                    chunkHashes = new[] { chunkHash },
                });

            Assert.Multiple(() =>
            {
                Assert.That(create.IsSuccessStatusCode, Is.False);
                Assert.That(update.IsSuccessStatusCode, Is.False);
            });
            Assert.That(await database.NodeFiles.CountAsync(file => file.NodeId == shared.Id && file.Name == "stolen.txt"), Is.EqualTo(0));
        }
    }
}
