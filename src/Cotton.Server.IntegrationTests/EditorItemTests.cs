// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.Net;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Files;
using Cotton.Models.Enums;
using Cotton.Nodes;
using Cotton.Server.IntegrationTests.Abstractions;
using Cotton.Server.Models.Dto;
using Cotton.Server.Models.Requests;

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public class EditorItemTests : UserAccessTestBase
    {
        private const string Owner = "items-owner";
        private const string Editor = "items-editor";

        private Guid _ownerId;
        private Guid _editorId;
        private NodeDto _ownerRoot = null!;
        private NodeDto _shared = null!;

        [Test]
        public async Task CreatedFileBelongsToOwnerAndUsesOwnerQuota()
        {
            await ShareFolderAsync();
            NodeFileManifestDto file = await UploadTextFileAsync(_shared, "created.txt", "created content");
            NodeDto folder = await CreateFolderAsync(_shared.Id, "created");
            Assert.That((await GetQuotaAsync()).UsedBytes, Is.Zero);

            await using (CottonDbContext database = CreateIsolatedDbContext())
            {
                NodeFile storedFile = await database.NodeFiles.AsNoTracking().SingleAsync(item => item.Id == file.Id);
                Node storedFolder = await database.Nodes.AsNoTracking().SingleAsync(item => item.Id == folder.Id);
                List<Guid> changeOwners = await database.SyncChanges
                    .Where(change => change.ItemId == file.Id || change.ItemId == folder.Id)
                    .Select(change => change.OwnerId).Distinct().ToListAsync();
                Assert.Multiple(() =>
                {
                    Assert.That(storedFile.OwnerId, Is.EqualTo(_ownerId));
                    Assert.That(storedFolder.OwnerId, Is.EqualTo(_ownerId));
                    Assert.That(storedFolder.LayoutId, Is.EqualTo(_shared.LayoutId));
                    Assert.That(changeOwners, Is.EqualTo(new[] { _ownerId }));
                });
            }

            await SignInAsync(Owner);
            Assert.That((await GetQuotaAsync()).UsedBytes, Is.EqualTo("created content".Length));
        }

        [Test]
        public async Task FullOwnerQuotaRejectsUploadsAndCopiesFromEditor()
        {
            await ShareFolderAsync();
            NodeFileManifestDto source = await UploadTextFileAsync(await GetRootAsync(), "own.txt", "own content");
            string chunkHash = await UploadChunkAndGetHashAsync("new content");
            await SignInAsync(Owner);
            await UploadTextFileAsync(_ownerRoot, "filler.txt", "filler that is longer than the limit");
            await SignInAsync(AdministratorUsername, AdministratorPassword);
            (await _client!.PatchAsJsonAsync("/api/v1/server/settings/default-user-storage-quota-bytes", 30L))
                .EnsureSuccessStatusCode();

            await SignInAsync(Editor);
            using HttpResponseMessage create = await _client.PostAsJsonAsync(
                "/api/v1/files/from-chunks",
                new CreateFileFromChunksRequestDto
                {
                    NodeId = _shared.Id,
                    Name = "new.txt",
                    ContentType = "text/plain",
                    ChunkHashes = [chunkHash],
                    Hash = chunkHash,
                });
            using HttpResponseMessage copy = await _client.PostAsJsonAsync(
                $"/api/v1/files/{source.Id}/copy", new CopyItemRequestDto { ParentId = _shared.Id });

            Assert.That(create.StatusCode, Is.EqualTo(HttpStatusCode.InsufficientStorage));
            Assert.That(copy.StatusCode, Is.EqualTo(HttpStatusCode.InsufficientStorage));
            Assert.That((await ReadChildrenAsync(_shared.Id)).Files, Is.Empty);
        }

        [Test]
        public async Task DeletedItemsGoToOwnersTrashAndCanBeRestoredByOwner()
        {
            await ShareFolderAsync();
            NodeFileManifestDto file = await UploadTextFileAsync(_shared, "deleted.txt", "deleted");
            NodeDto folder = await CreateFolderAsync(_shared.Id, "deleted");
            await UploadTextFileAsync(folder, "inside.txt", "inside");

            (await _client!.DeleteAsync($"/api/v1/files/{file.Id}")).EnsureSuccessStatusCode();
            (await _client.DeleteAsync($"/api/v1/layouts/nodes/{folder.Id}")).EnsureSuccessStatusCode();
            using HttpResponseMessage restoreByEditor = await _client.PostAsJsonAsync(
                $"/api/v1/files/{file.Id}/restore", new RestoreItemRequestDto());
            Assert.That(restoreByEditor.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            await using (CottonDbContext database = CreateIsolatedDbContext())
            {
                NodeFile trashed = await database.NodeFiles.AsNoTracking().Include(item => item.Node)
                    .SingleAsync(item => item.Id == file.Id);
                Assert.That(trashed.Node.Type, Is.EqualTo(NodeType.Trash));
                Assert.That(trashed.Node.OwnerId, Is.EqualTo(_ownerId));
                Assert.That(await database.Nodes.AnyAsync(node => node.OwnerId == _editorId && node.Type == NodeType.Trash
                    && node.ParentId != null), Is.False);
            }

            await SignInAsync(Owner);
            (await _client.PostAsJsonAsync($"/api/v1/files/{file.Id}/restore", new RestoreItemRequestDto()))
                .EnsureSuccessStatusCode();
            (await _client.PostAsJsonAsync($"/api/v1/layouts/nodes/{folder.Id}/restore", new RestoreItemRequestDto()))
                .EnsureSuccessStatusCode();
            NodeContentDto restored = await ReadChildrenAsync(_shared.Id);
            Assert.That(restored.Files.Single().Id, Is.EqualTo(file.Id));
            Assert.That(restored.Nodes.Single().Id, Is.EqualTo(folder.Id));
        }

        [Test]
        public async Task EditorCannotDeletePermanentlyExceptEmptyFolder()
        {
            await ShareFolderAsync();
            NodeFileManifestDto file = await UploadTextFileAsync(_shared, "kept.txt", "kept");
            NodeDto filled = await CreateFolderAsync(_shared.Id, "filled");
            NodeDto empty = await CreateFolderAsync(filled.Id, "empty");

            using HttpResponseMessage deleteFile = await _client!.DeleteAsync($"/api/v1/files/{file.Id}?skipTrash=true");
            using HttpResponseMessage deleteFolder = await _client.DeleteAsync(
                $"/api/v1/layouts/nodes/{filled.Id}?skipTrash=true");
            using HttpResponseMessage deleteBatch = await DeleteBatchAsync(true, (file.Id, BatchItemKind.File));
            using HttpResponseMessage deleteFilled = await _client.DeleteAsync(
                $"/api/v1/layouts/nodes/{filled.Id}?skipTrash=true&onlyIfEmpty=true");
            using HttpResponseMessage deleteEmpty = await _client.DeleteAsync(
                $"/api/v1/layouts/nodes/{empty.Id}?skipTrash=true&onlyIfEmpty=true");

            await using CottonDbContext database = CreateIsolatedDbContext();
            Assert.Multiple(async () =>
            {
                Assert.That(deleteFile.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(deleteFolder.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(deleteBatch.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(deleteFilled.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
                Assert.That(deleteEmpty.IsSuccessStatusCode, Is.True);
                Assert.That(await database.NodeFiles.AnyAsync(item => item.Id == file.Id), Is.True);
                Assert.That(await database.Nodes.AnyAsync(node => node.Id == filled.Id), Is.True);
                Assert.That(await database.Nodes.AnyAsync(node => node.Id == empty.Id), Is.False);
            });
        }

        [Test]
        public async Task BatchDeletionHandlesOwnSharedAndInaccessibleItems()
        {
            await ShareFolderAsync();
            NodeFileManifestDto sharedFile = await UploadTextFileAsync(_shared, "shared.txt", "shared");
            NodeDto sharedChild = await CreateFolderAsync(_shared.Id, "shared-child");
            NodeFileManifestDto ownFile = await UploadTextFileAsync(await GetRootAsync(), "own.txt", "own");
            await SignInAsync(Owner);
            NodeFileManifestDto privateFile = await UploadTextFileAsync(_ownerRoot, "private.txt", "private");

            await SignInAsync(Editor);
            using HttpResponseMessage response = await DeleteBatchAsync(
                false,
                (sharedFile.Id, BatchItemKind.File),
                (privateFile.Id, BatchItemKind.File),
                (sharedChild.Id, BatchItemKind.Folder),
                (ownFile.Id, BatchItemKind.File));
            response.EnsureSuccessStatusCode();
            List<BatchItemResultDto> results = (await response.Content.ReadFromJsonAsync<List<BatchItemResultDto>>())!;

            Assert.That(results.Select(result => result.Deleted), Is.EqualTo(new[] { true, false, true, true }));
            await using CottonDbContext database = CreateIsolatedDbContext();
            Dictionary<Guid, Node> parents = await database.NodeFiles.AsNoTracking()
                .Include(file => file.Node)
                .Where(file => file.Id == sharedFile.Id || file.Id == privateFile.Id || file.Id == ownFile.Id)
                .ToDictionaryAsync(file => file.Id, file => file.Node);
            Assert.Multiple(() =>
            {
                Assert.That(parents[sharedFile.Id].Type, Is.EqualTo(NodeType.Trash));
                Assert.That(parents[sharedFile.Id].OwnerId, Is.EqualTo(_ownerId));
                Assert.That(parents[ownFile.Id].Type, Is.EqualTo(NodeType.Trash));
                Assert.That(parents[ownFile.Id].OwnerId, Is.EqualTo(_editorId));
                Assert.That(parents[privateFile.Id].Type, Is.EqualTo(NodeType.Default));
            });
        }

        [Test]
        public async Task ItemsMoveOnlyBetweenEditableFoldersOfOneOwner()
        {
            await ShareFolderAsync();
            NodeDto target = await CreateFolderAsync(_shared.Id, "target");
            NodeDto folder = await CreateFolderAsync(_shared.Id, "folder");
            NodeFileManifestDto file = await UploadTextFileAsync(_shared, "file.txt", "file");
            NodeDto editorRoot = await GetRootAsync();
            NodeDto ownFolder = await CreateFolderAsync(editorRoot.Id, "own");
            NodeFileManifestDto ownFile = await UploadTextFileAsync(editorRoot, "own.txt", "own");

            Assert.Multiple(async () =>
            {
                Assert.That(await MoveFileAsync(file.Id, editorRoot.Id), Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That(await MoveFolderAsync(folder.Id, editorRoot.Id), Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That(await MoveFileAsync(ownFile.Id, _shared.Id), Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That(await MoveFolderAsync(ownFolder.Id, _shared.Id), Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That(await MoveFileAsync(file.Id, _ownerRoot.Id), Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(await MoveFolderAsync(folder.Id, _ownerRoot.Id), Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(await MoveFileAsync(file.Id, target.Id), Is.EqualTo(HttpStatusCode.OK));
                Assert.That(await MoveFolderAsync(folder.Id, target.Id), Is.EqualTo(HttpStatusCode.OK));
            });
            NodeContentDto moved = await ReadChildrenAsync(target.Id);
            Assert.That(moved.Files.Single().Id, Is.EqualTo(file.Id));
            Assert.That(moved.Nodes.Single().Id, Is.EqualTo(folder.Id));
        }

        private async Task ShareFolderAsync()
        {
            _ownerId = await CreateMemberAsync(Owner);
            _editorId = await CreateMemberAsync(Editor);
            await SignInAsync(Owner);
            _ownerRoot = await GetRootAsync();
            _shared = await CreateFolderAsync(_ownerRoot.Id, "shared");
            await GrantAsync(_shared.Id, Editor, NodeUserSharePermission.Editor);
            await SignInAsync(Editor);
        }

        private async Task<UserStorageQuotaDto> GetQuotaAsync()
            => (await _client!.GetFromJsonAsync<UserStorageQuotaDto>("/api/v1/users/me/storage-quota"))!;

        private async Task<HttpStatusCode> MoveFileAsync(Guid fileId, Guid parentId)
        {
            using HttpResponseMessage response = await _client!.PatchAsJsonAsync(
                $"/api/v1/files/{fileId}/move", new MoveFileRequestDto { ParentId = parentId });
            return response.StatusCode;
        }

        private async Task<HttpStatusCode> MoveFolderAsync(Guid nodeId, Guid parentId)
        {
            using HttpResponseMessage response = await _client!.PatchAsJsonAsync(
                $"/api/v1/layouts/nodes/{nodeId}/move", new MoveNodeRequestDto { ParentId = parentId });
            return response.StatusCode;
        }

        private Task<HttpResponseMessage> DeleteBatchAsync(bool skipTrash, params (Guid Id, BatchItemKind Kind)[] items)
            => _client!.PostAsJsonAsync("/api/v1/items/delete", new BatchItemsRequestDto
            {
                Items = [.. items.Select(item => new BatchItemRequestDto { Id = item.Id, Kind = item.Kind })],
                SkipTrash = skipTrash,
            });
    }
}
