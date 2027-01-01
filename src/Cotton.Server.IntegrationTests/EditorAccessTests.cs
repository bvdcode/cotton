// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.Net;
using Cotton.Database;
using Cotton.Database.Models.Enums;
using Cotton.Files;
using Cotton.Nodes;
using Cotton.Server.Abstractions;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.IntegrationTests.Abstractions;
using Cotton.Server.IntegrationTests.Helpers;
using Cotton.Server.Models.Dto;
using Cotton.Server.Models.Requests;
using EasyExtensions.Mediator;

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public class EditorAccessTests : UserAccessTestBase
    {
        private const string Owner = "access-owner";
        private const string Editor = "access-editor";

        protected override void ConfigureTestServices(IServiceCollection services)
            => services.AddSingleton<ILayoutMutationGate, LayoutMutationGateProbe>();

        [Test]
        public async Task EditorOfNestedFolderCannotReachSurroundingItems()
        {
            Guid ownerId = await CreateMemberAsync(Owner);
            await SignInAsync(Owner);
            PrivateUserData foreign = await CreatePrivateDataAsync(ownerId);
            await CreateMemberAsync(Editor);
            await SignInAsync(Owner);
            await GrantAsync(foreign.Nested.Id, Editor, NodeUserSharePermission.Editor);

            await SignInAsync(Editor);
            NodeDto ownFolder = await CreateFolderAsync((await GetRootAsync()).Id, "editor-own");
            NodeFileManifestDto ownFile = await UploadTextFileAsync(ownFolder, "editor.txt", "editor content");
            string ownChunkHash = await UploadChunkAndGetHashAsync("editor chunk");
            await ConfirmRecentFactorAsync();

            await AssertForeignAccessCasesAsync(
                foreign,
                [.. ForeignAccessCases.Create(foreign, ownFolder, ownFile, ownChunkHash)
                    .Where(item => !item.Path.EndsWith("/mount", StringComparison.Ordinal))]);
        }

        [TestCase(NodeUserSharePermission.Viewer, NodeUserSharePermission.Editor, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
        [TestCase(NodeUserSharePermission.Editor, NodeUserSharePermission.Viewer, HttpStatusCode.OK, HttpStatusCode.OK)]
        public async Task StrongestNestedGrantDecidesWhatCanBeChanged(
            NodeUserSharePermission outerPermission,
            NodeUserSharePermission innerPermission,
            HttpStatusCode outerFileStatus,
            HttpStatusCode innerFolderStatus)
        {
            await CreateMemberAsync(Owner);
            await CreateMemberAsync(Editor);
            await SignInAsync(Owner);
            NodeDto outer = await CreateFolderAsync((await GetRootAsync()).Id, "outer");
            NodeDto inner = await CreateFolderAsync(outer.Id, "inner");
            NodeFileManifestDto outerFile = await UploadTextFileAsync(outer, "outer.txt", "outer");
            NodeFileManifestDto innerFile = await UploadTextFileAsync(inner, "inner.txt", "inner");
            await GrantAsync(outer.Id, Editor, outerPermission);
            await GrantAsync(inner.Id, Editor, innerPermission);

            await SignInAsync(Editor);
            Assert.Multiple(async () =>
            {
                Assert.That(await RenameFolderAsync(outer.Id), Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(await RenameFileAsync(outerFile.Id), Is.EqualTo(outerFileStatus));
                Assert.That(await RenameFolderAsync(inner.Id), Is.EqualTo(innerFolderStatus));
                Assert.That(await RenameFileAsync(innerFile.Id), Is.EqualTo(HttpStatusCode.OK));
            });
        }

        [Test]
        public async Task EditorCannotChangeSharedFolderItselfOrItsAccess()
        {
            await CreateMemberAsync(Owner);
            Guid editorId = await CreateMemberAsync(Editor);
            await CreateMemberAsync("access-third");
            await SignInAsync(Owner);
            NodeDto root = await GetRootAsync();
            NodeDto shared = await CreateFolderAsync(root.Id, "shared");
            NodeDto otherShared = await CreateFolderAsync(root.Id, "other-shared");
            await GrantAsync(shared.Id, Editor, NodeUserSharePermission.Editor);
            await GrantAsync(otherShared.Id, Editor, NodeUserSharePermission.Editor);

            await SignInAsync(Editor);
            string path = $"/api/v1/layouts/nodes/{shared.Id}";
            using HttpResponseMessage delete = await _client!.DeleteAsync(path);
            using HttpResponseMessage deleteEmpty = await _client.DeleteAsync($"{path}?skipTrash=true&onlyIfEmpty=true");
            using HttpResponseMessage move = await _client.PatchAsJsonAsync(
                $"{path}/move", new MoveNodeRequestDto { ParentId = otherShared.Id });
            using HttpResponseMessage batch = await DeleteBatchAsync(false, (shared.Id, BatchItemKind.Folder));
            using HttpResponseMessage grant = await _client.PutAsJsonAsync(
                $"{path}/shares", new GrantNodeUserShareRequestDto("access-third", NodeUserSharePermission.Viewer));
            using HttpResponseMessage people = await _client.GetAsync($"{path}/shares");
            using HttpResponseMessage link = await _client.GetAsync($"{path}/share-link");

            Assert.Multiple(async () =>
            {
                Assert.That(delete.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(deleteEmpty.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(move.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(batch.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(await RenameFolderAsync(shared.Id), Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(grant.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(people.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(link.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            });
            await using CottonDbContext database = CreateIsolatedDbContext();
            Assert.That(await database.NodeUserShares.CountAsync(share => share.UserId == editorId), Is.EqualTo(2));
        }

        [Test]
        public async Task ChangedGrantAppliesToTheNextWrite()
        {
            await CreateMemberAsync(Owner);
            Guid editorId = await CreateMemberAsync(Editor);
            await SignInAsync(Owner);
            NodeDto shared = await CreateFolderAsync((await GetRootAsync()).Id, "shared");
            NodeFileManifestDto file = await UploadTextFileAsync(shared, "file.txt", "content");
            await GrantAsync(shared.Id, Editor, NodeUserSharePermission.Editor);
            string ownerToken = await LoginAsync(Owner, MemberPassword);
            string editorToken = await LoginAsync(Editor, MemberPassword);

            SetBearerToken(editorToken);
            HttpStatusCode asEditor = await RenameFileAsync(file.Id);
            SetBearerToken(ownerToken);
            await GrantAsync(shared.Id, Editor);
            SetBearerToken(editorToken);
            HttpStatusCode asViewer = await RenameFileAsync(file.Id);
            SetBearerToken(ownerToken);
            (await _client!.DeleteAsync($"/api/v1/layouts/nodes/{shared.Id}/shares/{editorId}")).EnsureSuccessStatusCode();
            SetBearerToken(editorToken);
            HttpStatusCode revoked = await RenameFileAsync(file.Id);

            Assert.Multiple(() =>
            {
                Assert.That(asEditor, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(asViewer, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(revoked, Is.EqualTo(HttpStatusCode.NotFound));
            });
        }

        [TestCase("create-folder")]
        [TestCase("create-file")]
        [TestCase("update-content")]
        [TestCase("rename-file")]
        [TestCase("rename-folder")]
        [TestCase("move-file")]
        [TestCase("move-folder")]
        [TestCase("file-metadata")]
        [TestCase("folder-metadata")]
        [TestCase("delete-file")]
        [TestCase("delete-folder")]
        [TestCase("batch-delete")]
        [TestCase("copy-into")]
        public async Task GrantRevokedWhileWriteWaitsIsRejected(string operation)
        {
            Guid ownerId = await CreateMemberAsync(Owner);
            Guid editorId = await CreateMemberAsync(Editor);
            await SignInAsync(Owner);
            NodeDto shared = await CreateFolderAsync((await GetRootAsync()).Id, "shared");
            NodeDto child = await CreateFolderAsync(shared.Id, "child");
            NodeDto target = await CreateFolderAsync(shared.Id, "target");
            NodeFileManifestDto file = await UploadTextFileAsync(shared, "file.txt", "content");
            await GrantAsync(shared.Id, Editor, NodeUserSharePermission.Editor);
            await SignInAsync(Editor);
            string chunkHash = await UploadChunkAndGetHashAsync("new content");

            string filePath = $"/api/v1/files/{file.Id}";
            string folderPath = $"/api/v1/layouts/nodes/{child.Id}";
            CreateFileFromChunksRequestDto content = new()
            {
                NodeId = shared.Id,
                Name = "new.txt",
                ContentType = "text/plain",
                ChunkHashes = [chunkHash],
                Hash = chunkHash,
            };
            Dictionary<string, string?> metadata = new() { ["custom"] = "changed" };
            Func<Task<HttpResponseMessage>> write = operation switch
            {
                "create-folder" => () => _client!.PutAsJsonAsync(
                    "/api/v1/layouts/nodes", new CreateNodeRequestDto { ParentId = shared.Id, Name = "new" }),
                "create-file" => () => _client!.PostAsJsonAsync("/api/v1/files/from-chunks", content),
                "update-content" => () => _client!.PatchAsJsonAsync($"{filePath}/update-content", content),
                "rename-file" => () => _client!.PatchAsJsonAsync(
                    $"{filePath}/rename", new RenameFileRequestDto { Name = "renamed.txt" }),
                "rename-folder" => () => _client!.PatchAsJsonAsync(
                    $"{folderPath}/rename", new RenameNodeRequestDto { Name = "renamed" }),
                "move-file" => () => _client!.PatchAsJsonAsync(
                    $"{filePath}/move", new MoveFileRequestDto { ParentId = target.Id }),
                "move-folder" => () => _client!.PatchAsJsonAsync(
                    $"{folderPath}/move", new MoveNodeRequestDto { ParentId = target.Id }),
                "file-metadata" => () => _client!.PatchAsJsonAsync($"{filePath}/metadata", metadata),
                "folder-metadata" => () => _client!.PatchAsJsonAsync($"{folderPath}/metadata", metadata),
                "delete-file" => () => _client!.DeleteAsync(filePath),
                "delete-folder" => () => _client!.DeleteAsync(folderPath),
                "batch-delete" => () => DeleteBatchAsync(false, (file.Id, BatchItemKind.File)),
                "copy-into" => () => _client!.PostAsJsonAsync(
                    $"{filePath}/copy", new CopyItemRequestDto { ParentId = target.Id }),
                _ => throw new ArgumentOutOfRangeException(nameof(operation)),
            };

            IReadOnlyList<string> before = await CaptureOwnerAsync(ownerId);
            LayoutMutationGateProbe gate = (LayoutMutationGateProbe)_factory!.Services.GetRequiredService<ILayoutMutationGate>();
            Task<HttpResponseMessage> pending;
            await using (IAsyncDisposable lease = await gate.EnterAsync(shared.LayoutId, CancellationToken.None))
            {
                pending = RunWithoutExecutionContextAsync(write);
                await gate.FirstBlockedLayout.WaitAsync(TimeSpan.FromSeconds(30));
                await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
                IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                Assert.That(await mediator.Send(new RevokeNodeUserShareRequest(ownerId, shared.Id, editorId)), Is.True);
            }

            using HttpResponseMessage response = await pending.WaitAsync(TimeSpan.FromSeconds(30));
            if (operation == "batch-delete")
            {
                List<BatchItemResultDto> results = (await response.Content.ReadFromJsonAsync<List<BatchItemResultDto>>())!;
                Assert.That(results.Single().Deleted, Is.False);
            }
            else
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            }
            Assert.That(await CaptureOwnerAsync(ownerId), Is.EqualTo(before));
        }

        private async Task<IReadOnlyList<string>> CaptureOwnerAsync(Guid ownerId)
        {
            await using CottonDbContext database = CreateIsolatedDbContext();
            List<string> nodes = await database.Nodes.Where(node => node.OwnerId == ownerId)
                .Select(node => $"{node.Id} {node.ParentId} {node.Name} {node.UpdatedAt}").ToListAsync();
            List<string> files = await database.NodeFiles.Where(file => file.OwnerId == ownerId)
                .Select(file => $"{file.Id} {file.NodeId} {file.Name} {file.FileManifestId} {file.UpdatedAt}").ToListAsync();
            return [.. nodes.Concat(files).Order()];
        }

        private async Task<HttpStatusCode> RenameFileAsync(Guid fileId)
        {
            using HttpResponseMessage response = await _client!.PatchAsJsonAsync(
                $"/api/v1/files/{fileId}/rename", new RenameFileRequestDto { Name = $"{Guid.NewGuid():N}.txt" });
            return response.StatusCode;
        }

        private async Task<HttpStatusCode> RenameFolderAsync(Guid nodeId)
        {
            using HttpResponseMessage response = await _client!.PatchAsJsonAsync(
                $"/api/v1/layouts/nodes/{nodeId}/rename", new RenameNodeRequestDto { Name = $"{Guid.NewGuid():N}" });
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
