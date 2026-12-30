// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Http.Headers;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Abstractions;
using EasyExtensions.Mediator;
using Cotton.Models.Enums;
using Cotton.Server.IntegrationTests.Abstractions;
using Cotton.Server.IntegrationTests.Helpers;
using Cotton.Server.Models.Dto;

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public class SharedCopyTests : UserAccessTestBase
    {
        protected override void ConfigureTestServices(IServiceCollection services)
            => services.AddSingleton<ILayoutMutationGate, LayoutMutationGateProbe>();

        [Test]
        public async Task RecipientCopiesSharedFileAndFolderIntoOwnStorage()
        {
            Guid ownerId = await CreateMemberAsync("copy-source-owner");
            await SignInAsync("copy-source-owner");
            PrivateUserData source = await CreatePrivateDataAsync(ownerId);
            Guid recipientId = await CreateMemberAsync("copy-recipient");

            await SignInAsync("copy-source-owner");
            await GrantAsync(source.Folder.Id, "copy-recipient");
            long sourceSyncBefore = await CountSyncChangesAsync(ownerId);
            long sourceBytes = await GetFileSizeAsync(source.File.Id);

            await SignInAsync("copy-recipient");
            NodeDto destination = await CreateFolderAsync((await GetRootAsync()).Id, "copies");
            using HttpResponseMessage fileResponse = await _client.PostAsJsonAsync(
                $"/api/v1/files/{source.File.Id}/copy", new { parentId = destination.Id });
            using HttpResponseMessage folderResponse = await _client.PostAsJsonAsync(
                $"/api/v1/layouts/nodes/{source.Folder.Id}/copy", new { parentId = destination.Id });
            fileResponse.EnsureSuccessStatusCode();
            folderResponse.EnsureSuccessStatusCode();
            NodeFileManifestDto copiedFile = (await fileResponse.Content.ReadFromJsonAsync<NodeFileManifestDto>())!;
            NodeDto copiedFolder = (await folderResponse.Content.ReadFromJsonAsync<NodeDto>())!;

            Assert.That(await _client.GetStringAsync($"/api/v1/files/{copiedFile.Id}/content"),
                Is.EqualTo($"{source.Marker} second"));
            NodeContentDto copiedContents = (await _client.GetFromJsonAsync<NodeContentDto>(
                $"/api/v1/layouts/nodes/{copiedFolder.Id}/children"))!;
            NodeFileManifestDto copiedNestedFile = copiedContents.Files.Single(file => file.Name == source.File.Name);
            Assert.That(await _client.GetStringAsync($"/api/v1/files/{copiedNestedFile.Id}/content"),
                Is.EqualTo($"{source.Marker} second"));

            await using (AsyncServiceScope scope = _factory!.Services.CreateAsyncScope())
            {
                CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
                NodeFile storedCopy = await database.NodeFiles.AsNoTracking().SingleAsync(file => file.Id == copiedFile.Id);
                NodeFile storedSource = await database.NodeFiles.AsNoTracking().SingleAsync(file => file.Id == source.File.Id);
                Node copiedFolderEntity = await database.Nodes.AsNoTracking().SingleAsync(node => node.Id == copiedFolder.Id);
                Assert.Multiple(() =>
                {
                    Assert.That(storedCopy.OwnerId, Is.EqualTo(recipientId));
                    Assert.That(storedCopy.OriginalNodeFileId, Is.EqualTo(storedCopy.Id));
                    Assert.That(storedCopy.FileManifestId, Is.EqualTo(storedSource.FileManifestId));
                    Assert.That(copiedFolderEntity.OwnerId, Is.EqualTo(recipientId));
                    Assert.That(copiedFolderEntity.LayoutId, Is.EqualTo(destination.LayoutId));
                    Assert.That(database.NodeUserShares.Any(share => share.NodeId == copiedFolder.Id), Is.False);
                    Assert.That(database.SyncChanges.Count(change => change.OwnerId == ownerId), Is.EqualTo(sourceSyncBefore));
                    Assert.That(database.SyncChanges.Any(change => change.OwnerId == recipientId && change.ItemId == copiedFile.Id
                        && change.Kind == SyncChangeKind.FileCreated), Is.True);
                });
            }

            UserStorageQuotaDto recipientQuota = (await _client.GetFromJsonAsync<UserStorageQuotaDto>(
                "/api/v1/users/me/storage-quota"))!;
            Assert.That(recipientQuota.UsedBytes, Is.EqualTo(sourceBytes * 2));

            await SignInAsync("copy-source-owner");
            using (HttpResponseMessage revoke = await _client.DeleteAsync(
                       $"/api/v1/layouts/nodes/{source.Folder.Id}/shares/{recipientId}"))
            {
                revoke.EnsureSuccessStatusCode();
            }
            await SignInAsync("copy-recipient");
            Assert.That(await _client.GetStringAsync($"/api/v1/files/{copiedFile.Id}/content"),
                Is.EqualTo($"{source.Marker} second"));
        }

        [Test]
        public async Task RecipientCopyUsesOwnQuotaAndRejectsSharedDestination()
        {
            Guid ownerId = await CreateMemberAsync("copy-quota-owner");
            await SignInAsync("copy-quota-owner");
            PrivateUserData source = await CreatePrivateDataAsync(ownerId);
            Guid recipientId = await CreateMemberAsync("copy-quota-recipient");

            await SignInAsync("testuser", "testpassword");
            using (HttpResponseMessage quota = await _client!.PatchAsJsonAsync(
                       "/api/v1/server/settings/default-user-storage-quota-bytes", 1L))
            {
                quota.EnsureSuccessStatusCode();
            }
            await SignInAsync("copy-quota-owner");
            await GrantAsync(source.Folder.Id, "copy-quota-recipient");
            UserStorageQuotaDto ownerBefore = (await _client.GetFromJsonAsync<UserStorageQuotaDto>(
                "/api/v1/users/me/storage-quota"))!;

            await SignInAsync("copy-quota-recipient");
            NodeDto root = await GetRootAsync();
            using HttpResponseMessage quotaFailure = await _client.PostAsJsonAsync(
                $"/api/v1/files/{source.File.Id}/copy", new { parentId = root.Id });
            using HttpResponseMessage sharedDestination = await _client.PostAsJsonAsync(
                $"/api/v1/files/{source.File.Id}/copy", new { parentId = source.Folder.Id });
            Assert.That(quotaFailure.StatusCode, Is.EqualTo(HttpStatusCode.InsufficientStorage));
            Assert.That(sharedDestination.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            NodeContentDto recipientRootContents = (await _client.GetFromJsonAsync<NodeContentDto>(
                $"/api/v1/layouts/nodes/{root.Id}/children"))!;
            Assert.That(recipientRootContents.Files, Is.Empty);

            await SignInAsync("copy-quota-owner");
            UserStorageQuotaDto ownerAfter = (await _client.GetFromJsonAsync<UserStorageQuotaDto>(
                "/api/v1/users/me/storage-quota"))!;
            Assert.That(ownerAfter.UsedBytes, Is.EqualTo(ownerBefore.UsedBytes));
        }

        [Test]
        public async Task RecipientCopiesCompleteNestedTreeWithNamesContentOwnerAndLayout()
        {
            Guid ownerId = await CreateMemberAsync("copy-tree-owner");
            await SignInAsync("copy-tree-owner");
            NodeDto ownerRoot = await GetRootAsync();
            NodeDto source = await CreateFolderAsync(ownerRoot.Id, "source-tree");
            NodeDto first = await CreateFolderAsync(source.Id, "first");
            NodeDto second = await CreateFolderAsync(first.Id, "second");
            NodeFileManifestDto firstFile = await UploadTextFileAsync(source, "root.txt", "root-content");
            NodeFileManifestDto secondFile = await UploadTextFileAsync(first, "first.txt", "first-content");
            NodeFileManifestDto thirdFile = await UploadTextFileAsync(second, "second.txt", "second-content");
            Guid recipientId = await CreateMemberAsync("copy-tree-recipient");
            await SignInAsync("copy-tree-owner");
            await GrantAsync(source.Id, "copy-tree-recipient");

            await SignInAsync("copy-tree-recipient");
            NodeDto destination = await CreateFolderAsync((await GetRootAsync()).Id, "tree-copies");
            using HttpResponseMessage response = await _client!.PostAsJsonAsync(
                $"/api/v1/layouts/nodes/{source.Id}/copy", new { parentId = destination.Id });
            response.EnsureSuccessStatusCode();
            NodeDto copied = (await response.Content.ReadFromJsonAsync<NodeDto>())!;

            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            List<Node> sourceNodes = await ReadDescendantNodesAsync(database, source.Id);
            List<NodeFile> sourceFiles = await database.NodeFiles.AsNoTracking()
                .Where(file => sourceNodes.Select(node => node.Id).Append(source.Id).Contains(file.NodeId))
                .ToListAsync();
            List<Node> copiedNodes = await ReadDescendantNodesAsync(database, copied.Id);
            List<NodeFile> copiedFiles = await database.NodeFiles.AsNoTracking().Include(file => file.Node)
                .Where(file => copiedNodes.Select(node => node.Id).Append(copied.Id).Contains(file.NodeId))
                .ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(copiedNodes.Select(node => node.Name), Is.EquivalentTo(sourceNodes.Select(node => node.Name)));
                Assert.That(copiedFiles.Select(file => file.Name), Is.EquivalentTo(sourceFiles.Select(file => file.Name)));
                Assert.That(copiedNodes.All(node => node.OwnerId == recipientId && node.LayoutId == destination.LayoutId), Is.True);
                Assert.That(copiedFiles.All(file => file.OwnerId == recipientId && file.Node.LayoutId == destination.LayoutId), Is.True);
                Assert.That(sourceNodes.Count, Is.EqualTo(2));
                Assert.That(sourceFiles.Count, Is.EqualTo(3));
                Assert.That(firstFile.Name, Is.EqualTo("root.txt"));
                Assert.That(secondFile.Name, Is.EqualTo("first.txt"));
                Assert.That(thirdFile.Name, Is.EqualTo("second.txt"));
            });
            foreach (NodeFile file in copiedFiles)
            {
                string expected = file.Name switch
                {
                    "root.txt" => "root-content",
                    "first.txt" => "first-content",
                    "second.txt" => "second-content",
                    _ => throw new InvalidOperationException(file.Name),
                };
                Assert.That(await _client.GetStringAsync($"/api/v1/files/{file.Id}/content"), Is.EqualTo(expected));
            }
        }

        [Test]
        public async Task RecipientCopyConflictAndOverwriteOnlyChangesActorsFile()
        {
            await CreateMemberAsync("copy-conflict-owner");
            await SignInAsync("copy-conflict-owner");
            NodeDto source = await CreateFolderAsync((await GetRootAsync()).Id, "shared-source");
            NodeFileManifestDto sourceFile = await UploadTextFileAsync(source, "conflict.txt", "source-content");
            Guid recipientId = await CreateMemberAsync("copy-conflict-recipient");
            await SignInAsync("copy-conflict-owner");
            await GrantAsync(source.Id, "copy-conflict-recipient");
            await SignInAsync("copy-conflict-recipient");
            NodeDto destination = await CreateFolderAsync((await GetRootAsync()).Id, "destination");
            NodeFileManifestDto existing = await UploadTextFileAsync(destination, "conflict.txt", "actor-content");

            using HttpResponseMessage conflict = await _client!.PostAsJsonAsync(
                $"/api/v1/files/{sourceFile.Id}/copy", new { parentId = destination.Id });
            using HttpResponseMessage overwrite = await _client.PostAsJsonAsync(
                $"/api/v1/files/{sourceFile.Id}/copy", new { parentId = destination.Id, overwrite = true });
            Assert.That(conflict.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            overwrite.EnsureSuccessStatusCode();
            NodeFileManifestDto copied = (await overwrite.Content.ReadFromJsonAsync<NodeFileManifestDto>())!;
            Assert.Multiple(() =>
            {
                Assert.That(copied.Id, Is.Not.EqualTo(existing.Id));
                Assert.That(copied.NodeId, Is.EqualTo(destination.Id));
            });
            Assert.That(await _client.GetStringAsync($"/api/v1/files/{copied.Id}/content"), Is.EqualTo("source-content"));
            Assert.That((await ReadChildrenAsync(destination.Id)).Files.Select(file => file.Id), Is.EquivalentTo(new[] { copied.Id }));
            Assert.That(await _client.GetStringAsync($"/api/v1/files/{sourceFile.Id}/content"), Is.EqualTo("source-content"));
        }

        [Test]
        public async Task CopyRejectsThirdPartyAndTrashedOwnDestinations()
        {
            await CreateMemberAsync("copy-destination-owner");
            await SignInAsync("copy-destination-owner");
            NodeDto source = await CreateFolderAsync((await GetRootAsync()).Id, "shared-source");
            NodeFileManifestDto sourceFile = await UploadTextFileAsync(source, "source.txt", "source");
            await CreateMemberAsync("copy-destination-recipient");
            await CreateMemberAsync("copy-destination-third");
            await SignInAsync("copy-destination-owner");
            await GrantAsync(source.Id, "copy-destination-recipient");
            await SignInAsync("copy-destination-third");
            NodeDto thirdFolder = await CreateFolderAsync((await GetRootAsync()).Id, "third-folder");
            await SignInAsync("copy-destination-recipient");
            NodeDto ownFolder = await CreateFolderAsync((await GetRootAsync()).Id, "trash-destination");
            using (HttpResponseMessage trash = await _client!.DeleteAsync($"/api/v1/layouts/nodes/{ownFolder.Id}"))
            {
                trash.EnsureSuccessStatusCode();
            }
            using HttpResponseMessage third = await _client.PostAsJsonAsync(
                $"/api/v1/files/{sourceFile.Id}/copy", new { parentId = thirdFolder.Id });
            using HttpResponseMessage trashed = await _client.PostAsJsonAsync(
                $"/api/v1/files/{sourceFile.Id}/copy", new { parentId = ownFolder.Id });
            Assert.That(third.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(trashed.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }

        [Test]
        public async Task FolderCopyOverActorsQuotaRollsBackEveryCreatedItem()
        {
            await CreateMemberAsync("copy-folder-quota-owner");
            await SignInAsync("copy-folder-quota-owner");
            NodeDto source = await CreateFolderAsync((await GetRootAsync()).Id, "quota-source");
            await CreateFolderAsync(source.Id, "nested");
            await UploadTextFileAsync(source, "large.txt", "large folder content");
            await CreateMemberAsync("copy-folder-quota-recipient");
            await SignInAsync("testuser", "testpassword");
            using (HttpResponseMessage quota = await _client!.PatchAsJsonAsync(
                       "/api/v1/server/settings/default-user-storage-quota-bytes", 1L))
            {
                quota.EnsureSuccessStatusCode();
            }
            await SignInAsync("copy-folder-quota-owner");
            await GrantAsync(source.Id, "copy-folder-quota-recipient");
            await SignInAsync("copy-folder-quota-recipient");
            NodeDto root = await GetRootAsync();
            using HttpResponseMessage response = await _client!.PostAsJsonAsync(
                $"/api/v1/layouts/nodes/{source.Id}/copy", new { parentId = root.Id });
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.InsufficientStorage));
            Assert.That((await ReadChildrenAsync(root.Id)).Nodes, Is.Empty);
        }

        [Test]
        public async Task RevokedAccessWhileCopyWaitsForSourceGateIsRejected()
        {
            Guid ownerId = await CreateMemberAsync("copy-gate-owner");
            await SignInAsync("copy-gate-owner");
            NodeDto source = await CreateFolderAsync((await GetRootAsync()).Id, "gate-source");
            NodeFileManifestDto sourceFile = await UploadTextFileAsync(source, "gate.txt", "gate-content");
            Guid recipientId = await CreateMemberAsync("copy-gate-recipient");
            await SignInAsync("copy-gate-owner");
            await GrantAsync(source.Id, "copy-gate-recipient");
            await SignInAsync("copy-gate-recipient");
            NodeDto destination = await CreateFolderAsync((await GetRootAsync()).Id, "gate-destination");
            LayoutMutationGateProbe gate = (LayoutMutationGateProbe)_factory!.Services.GetRequiredService<ILayoutMutationGate>();
            Task<HttpResponseMessage> pending;
            await using (IAsyncDisposable lease = await gate.EnterAsync(source.LayoutId, CancellationToken.None))
            {
                pending = RunWithoutExecutionContextAsync(() => _client!.PostAsJsonAsync(
                    $"/api/v1/files/{sourceFile.Id}/copy", new { parentId = destination.Id }));
                Guid blocked = await gate.FirstBlockedLayout.WaitAsync(TimeSpan.FromSeconds(30));
                Assert.That(blocked, Is.EqualTo(source.LayoutId));
                await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
                IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                Assert.That(await mediator.Send(new RevokeNodeUserShareRequest(ownerId, source.Id, recipientId)), Is.True);
            }

            using HttpResponseMessage response = await pending.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await ReadChildrenAsync(destination.Id)).Files, Is.Empty);
        }

        [Test]
        public async Task TwoUsersCopyFromEachOtherConcurrently()
        {
            await CreateMemberAsync("copy-cycle-first");
            await SignInAsync("copy-cycle-first");
            NodeDto firstSource = await CreateFolderAsync((await GetRootAsync()).Id, "first-source");
            await UploadTextFileAsync(firstSource, "first.txt", "first");
            await CreateMemberAsync("copy-cycle-second");
            await SignInAsync("copy-cycle-second");
            NodeDto secondSource = await CreateFolderAsync((await GetRootAsync()).Id, "second-source");
            await UploadTextFileAsync(secondSource, "second.txt", "second");
            await SignInAsync("copy-cycle-first");
            await GrantAsync(firstSource.Id, "copy-cycle-second");
            await SignInAsync("copy-cycle-second");
            await GrantAsync(secondSource.Id, "copy-cycle-first");
            using HttpClient firstClient = _factory!.CreateClient();
            using HttpClient secondClient = _factory.CreateClient();
            firstClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer", await LoginViaClientAsync(firstClient, "copy-cycle-first"));
            secondClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer", await LoginViaClientAsync(secondClient, "copy-cycle-second"));
            NodeDto firstRoot = (await firstClient.GetFromJsonAsync<NodeDto>("/api/v1/layouts/resolver"))!;
            NodeDto secondRoot = (await secondClient.GetFromJsonAsync<NodeDto>("/api/v1/layouts/resolver"))!;
            List<Task<HttpResponseMessage>> requests = [];
            for (int index = 0; index < 3; index++)
            {
                requests.Add(firstClient.PostAsJsonAsync($"/api/v1/layouts/nodes/{secondSource.Id}/copy",
                    new { parentId = firstRoot.Id, name = $"from-second-{index}" }));
                requests.Add(secondClient.PostAsJsonAsync($"/api/v1/layouts/nodes/{firstSource.Id}/copy",
                    new { parentId = secondRoot.Id, name = $"from-first-{index}" }));
            }
            HttpResponseMessage[] responses = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(20));
            foreach (HttpResponseMessage response in responses)
            {
                using (response)
                {
                    response.EnsureSuccessStatusCode();
                }
            }
        }

        [Test]
        public async Task UnrelatedAndRevokedRecipientsCannotCopy()
        {
            Guid ownerId = await CreateMemberAsync("copy-access-owner");
            await SignInAsync("copy-access-owner");
            NodeDto source = await CreateFolderAsync((await GetRootAsync()).Id, "access-source");
            NodeFileManifestDto sourceFile = await UploadTextFileAsync(source, "access.txt", "access");
            await CreateMemberAsync("copy-access-recipient");
            await CreateMemberAsync("copy-access-unrelated");
            await SignInAsync("copy-access-owner");
            await GrantAsync(source.Id, "copy-access-recipient");
            await SignInAsync("copy-access-recipient");
            NodeDto destination = await CreateFolderAsync((await GetRootAsync()).Id, "access-destination");
            await SignInAsync("copy-access-owner");
            await RevokeAsync(source.Id, "copy-access-recipient");
            await SignInAsync("copy-access-recipient");
            using HttpResponseMessage revoked = await _client!.PostAsJsonAsync(
                $"/api/v1/files/{sourceFile.Id}/copy", new { parentId = destination.Id });
            await SignInAsync("copy-access-unrelated");
            using HttpResponseMessage unrelated = await _client.PostAsJsonAsync(
                $"/api/v1/files/{sourceFile.Id}/copy", new { parentId = (await GetRootAsync()).Id });
            Assert.That(revoked.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(unrelated.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }

        private async Task GrantAsync(Guid nodeId, string username)
        {
            using HttpResponseMessage response = await _client!.PutAsJsonAsync(
                $"/api/v1/layouts/nodes/{nodeId}/shares", new { username });
            response.EnsureSuccessStatusCode();
        }

        private async Task RevokeAsync(Guid nodeId, string username)
        {
            Guid userId;
            await using (AsyncServiceScope scope = _factory!.Services.CreateAsyncScope())
            {
                CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
                userId = await database.Users.Where(user => user.Username == username).Select(user => user.Id).SingleAsync();
            }
            using HttpResponseMessage response = await _client!.DeleteAsync(
                $"/api/v1/layouts/nodes/{nodeId}/shares/{userId}");
            response.EnsureSuccessStatusCode();
        }

        private async Task<long> CountSyncChangesAsync(Guid ownerId)
        {
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            return await database.SyncChanges.LongCountAsync(change => change.OwnerId == ownerId);
        }

        private async Task<long> GetFileSizeAsync(Guid fileId)
        {
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            return await database.NodeFiles.Where(file => file.Id == fileId).Select(file => file.FileManifest.SizeBytes).SingleAsync();
        }

        private async Task<NodeContentDto> ReadChildrenAsync(Guid nodeId)
            => (await _client!.GetFromJsonAsync<NodeContentDto>($"/api/v1/layouts/nodes/{nodeId}/children"))!;

        private static async Task<List<Node>> ReadDescendantNodesAsync(CottonDbContext database, Guid rootId)
        {
            List<Node> result = [];
            List<Guid> pending = [rootId];
            while (pending.Count > 0)
            {
                Guid parentId = pending[^1];
                pending.RemoveAt(pending.Count - 1);
                List<Node> children = await database.Nodes.AsNoTracking().Where(node => node.ParentId == parentId).ToListAsync();
                result.AddRange(children);
                pending.AddRange(children.Select(node => node.Id));
            }
            return result;
        }

        private static Task<HttpResponseMessage> RunWithoutExecutionContextAsync(Func<Task<HttpResponseMessage>> action)
        {
            using (ExecutionContext.SuppressFlow())
            {
                return Task.Run(action);
            }
        }

        private static async Task<string> LoginViaClientAsync(HttpClient client, string username)
        {
            using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/auth/login", new
            {
                Username = username,
                Password = MemberPassword,
            });
            response.EnsureSuccessStatusCode();
            TokenPairResponseDto token = (await response.Content.ReadFromJsonAsync<TokenPairResponseDto>())!;
            return token.AccessToken;
        }
    }
}
