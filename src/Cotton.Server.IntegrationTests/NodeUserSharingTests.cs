// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Http.Headers;
using System.IO.Compression;
using System.Text;
using Cotton.Files;
using Cotton.Nodes;
using Cotton.Database;
using Cotton.Database.Models.Enums;
using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Models;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Server.Models.Requests;
using Cotton.Server.Models.Dto;
using Cotton.Server.IntegrationTests.Abstractions;
using Cotton.Topology.Abstractions;
using EasyExtensions.Mediator;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public class NodeUserSharingTests : UserAccessTestBase
    {
        [Test]
        public async Task ViewerCanReadAndRevocationInvalidatesIssuedLinks()
        {
            string ownerToken = await LoginAsync();
            SetBearerToken(ownerToken);
            Guid recipient = await CreateMemberAsync("stageviewer");
            SetBearerToken(ownerToken);
            NodeDto root = await GetRootAsync();
            NodeDto folder = await CreateFolderAsync(root.Id, "stage-shared");
            NodeDto nested = await CreateFolderAsync(folder.Id, "nested");
            NodeFileManifestDto file = await UploadTextFileAsync(nested, "shared.txt", "shared content");

            using HttpResponseMessage grant = await _client!.PutAsJsonAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares",
                new { username = " stageviewer ", permission = "Viewer" });
            Assert.That(grant.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            string recipientToken = await LoginAsync("stageviewer", "UserPass_123");
            SetBearerToken(recipientToken);
            NodeUserShareDto[] received = await _client.GetFromJsonAsync<NodeUserShareDto[]>(
                "/api/v1/layouts/shared-with-me") ?? [];
            Assert.That(received.Single().NodeId, Is.EqualTo(folder.Id));

            using HttpResponseMessage nodeResponse = await _client.GetAsync(
                $"/api/v1/layouts/nodes/{folder.Id}");
            Assert.That(nodeResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            NodeDto sharedRoot = (await nodeResponse.Content.ReadFromJsonAsync<NodeDto>())!;
            Assert.That(sharedRoot.ParentId, Is.Null);

            using HttpResponseMessage ancestors = await _client.GetAsync(
                $"/api/v1/layouts/nodes/{nested.Id}/ancestors");
            Assert.That(ancestors.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            NodeDto[] ancestorNodes = (await ancestors.Content.ReadFromJsonAsync<NodeDto[]>())!;
            Assert.That(ancestorNodes.Select(node => node.Id), Is.EqualTo(new[] { folder.Id }));
            Assert.That(ancestorNodes[0].ParentId, Is.Null);

            using HttpResponseMessage content = await _client.GetAsync(
                $"/api/v1/files/{file.Id}/content");
            Assert.That(await content.Content.ReadAsStringAsync(), Is.EqualTo("shared content"));
            using HttpResponseMessage chunk = await _client.GetAsync(
                $"/api/v1/files/{file.Id}/content?chunkNumber=0");
            Assert.That(await chunk.Content.ReadAsStringAsync(), Is.EqualTo("shared content"));

            using HttpResponseMessage tokenResponse = await _client.PostAsync(
                $"/api/v1/files/{file.Id}/download-token?expireAfterMinutes=30",
                null);
            string tokenBody = await tokenResponse.Content.ReadAsStringAsync();
            Assert.That(tokenResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), tokenBody);
            string downloadUrl = tokenBody.Trim('"');
            using HttpResponseMessage archive = await _client.PostAsJsonAsync(
                "/api/v1/archives/download-link",
                new { nodeIds = new[] { folder.Id } });
            Assert.That(archive.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            ArchiveDownloadLinkDto archiveLink = (await archive.Content.ReadFromJsonAsync<ArchiveDownloadLinkDto>())!;

            SetBearerToken(ownerToken);
            using HttpResponseMessage revoke = await _client.DeleteAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares/{recipient}");
            Assert.That(revoke.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

            SetBearerToken(recipientToken);
            using HttpResponseMessage revokedNode = await _client.GetAsync(
                $"/api/v1/layouts/nodes/{folder.Id}");
            Assert.That(revokedNode.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            using HttpResponseMessage revokedToken = await _client.GetAsync(downloadUrl);
            Assert.That(revokedToken.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            using HttpResponseMessage revokedChunk = await _client.GetAsync(
                $"/api/v1/files/{file.Id}/content?chunkNumber=0");
            Assert.That(revokedChunk.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            using HttpResponseMessage revokedArchive = await _client.GetAsync(archiveLink.Url);
            Assert.That(revokedArchive.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            SetBearerToken(ownerToken);
            using HttpResponseMessage grantAgain = await _client.PutAsJsonAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares",
                new { username = "stageviewer", permission = "Viewer" });
            Assert.That(grantAgain.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            SetBearerToken(recipientToken);
            using HttpResponseMessage leave = await _client.DeleteAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares/{recipient}");
            Assert.That(leave.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        }

        [Test]
        public async Task RecipientHlsPlaybackIsRevokedForAllPlaylistRequests()
        {
            string ownerToken = await LoginAsync();
            SetBearerToken(ownerToken);
            Guid recipient = await CreateMemberAsync("hls-recipient");
            SetBearerToken(ownerToken);
            NodeDto folder = await CreateFolderAsync((await GetRootAsync()).Id, "hls-shared");
            NodeFileManifestDto video = await UploadVideoAsync(folder);
            await GrantAsync(folder.Id, "hls-recipient");

            string recipientToken = await LoginAsync("hls-recipient", "UserPass_123");
            SetBearerToken(recipientToken);
            using HttpResponseMessage issued = await _client!.PostAsync(
                $"/api/v1/files/{video.Id}/download-token",
                null);
            string downloadToken = (await issued.Content.ReadAsStringAsync()).Trim('"');
            string masterUrl = downloadToken.Replace("/download?", "/hls/master.m3u8?", StringComparison.Ordinal);
            string master = await _client.GetStringAsync(masterUrl);
            string playlistUrl = FirstHlsUrl(master);
            string playlist = await _client.GetStringAsync(playlistUrl);
            string segmentUrl = FirstHlsUrl(playlist);
            using HttpResponseMessage segment = await _client.GetAsync(segmentUrl);
            Assert.That(segment.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            SetBearerToken(ownerToken);
            using HttpResponseMessage revoke = await _client.DeleteAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares/{recipient}");
            Assert.That(revoke.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

            SetBearerToken(recipientToken);
            using HttpResponseMessage refusedMaster = await _client.GetAsync(masterUrl);
            using HttpResponseMessage refusedPlaylist = await _client.GetAsync(playlistUrl);
            using HttpResponseMessage refusedSegment = await _client.GetAsync(segmentUrl);
            Assert.Multiple(() =>
            {
                Assert.That(refusedMaster.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(refusedPlaylist.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(refusedSegment.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            });
        }

        [Test]
        public async Task RecipientCannotAccessTheOwnersPrivateData()
        {
            Guid ownerId = await CreateMemberAsync("share-owner");
            await SignInAsync("share-owner");
            PrivateUserData foreign = await CreatePrivateDataAsync(ownerId);
            NodeDto sharedFolder = await CreateFolderAsync(foreign.Root.Id, "shared-for-recipient");
            await CreateMemberAsync("share-recipient");
            await SignInAsync("share-owner");
            await GrantAsync(sharedFolder.Id, "share-recipient");

            await SignInAsync("share-recipient");
            NodeDto recipientRoot = await GetRootAsync();
            NodeDto ownFolder = await CreateFolderAsync(recipientRoot.Id, "recipient-private");
            NodeFileManifestDto ownFile = await UploadTextFileAsync(ownFolder, "recipient.txt", "recipient content");
            string ownChunk = await UploadChunkAndGetHashAsync("recipient chunk");
            await ConfirmRecentFactorAsync();

            IReadOnlyList<ForeignAccessCase> cases = ForeignAccessCases.Create(
                foreign,
                ownFolder,
                ownFile,
                ownChunk);
            await AssertForeignAccessCasesAsync(foreign, cases);
        }

        [Test]
        public async Task AncestorsStartAtTheUpperSharedFolderAndHideParents()
        {
            string ownerToken = await LoginAsync();
            SetBearerToken(ownerToken);
            Guid recipient = await CreateMemberAsync("share-ancestry");
            SetBearerToken(ownerToken);
            NodeDto root = await GetRootAsync();
            NodeDto parent = await CreateFolderAsync(root.Id, "private-parent");
            NodeDto upper = await CreateFolderAsync(parent.Id, "upper-shared");
            NodeDto lower = await CreateFolderAsync(upper.Id, "lower-shared");
            await GrantAsync(upper.Id, "share-ancestry");
            await GrantAsync(lower.Id, "share-ancestry");

            string recipientToken = await LoginAsync("share-ancestry", "UserPass_123");
            SetBearerToken(recipientToken);
            string nodeBody = await _client!.GetStringAsync($"/api/v1/layouts/nodes/{upper.Id}");
            string childrenBody = await _client.GetStringAsync($"/api/v1/layouts/nodes/{upper.Id}/children");
            NodeDto[] ancestors = await _client.GetFromJsonAsync<NodeDto[]>(
                $"/api/v1/layouts/nodes/{lower.Id}/ancestors") ?? [];
            Assert.Multiple(() =>
            {
                Assert.That(nodeBody, Does.Not.Contain(parent.Id.ToString()));
                Assert.That(nodeBody, Does.Not.Contain("private-parent"));
                Assert.That(childrenBody, Does.Not.Contain(parent.Id.ToString()));
                Assert.That(childrenBody, Does.Not.Contain("private-parent"));
                Assert.That(ancestors.Select(node => node.Id), Is.EqualTo(new[] { upper.Id }));
                Assert.That(ancestors[0].ParentId, Is.Null);
            });
        }

        [Test]
        public async Task TrashHidesSharedFolderAndOwnerCanRevokeWhileTrashed()
        {
            string ownerToken = await LoginAsync();
            SetBearerToken(ownerToken);
            Guid recipient = await CreateMemberAsync("share-trash");
            SetBearerToken(ownerToken);
            NodeDto folder = await CreateFolderAsync((await GetRootAsync()).Id, "shared-trash");
            await GrantAsync(folder.Id, "share-trash");

            using HttpResponseMessage trash = await _client!.DeleteAsync($"/api/v1/layouts/nodes/{folder.Id}");
            Assert.That(trash.IsSuccessStatusCode, Is.True);
            string recipientToken = await LoginAsync("share-trash", "UserPass_123");
            SetBearerToken(recipientToken);
            using HttpResponseMessage hidden = await _client.GetAsync($"/api/v1/layouts/nodes/{folder.Id}");
            Assert.That(hidden.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            NodeUserShareDto[] shared = await _client.GetFromJsonAsync<NodeUserShareDto[]>(
                "/api/v1/layouts/shared-with-me") ?? [];
            Assert.That(shared.Any(item => item.NodeId == folder.Id), Is.False);

            SetBearerToken(ownerToken);
            using HttpResponseMessage revoke = await _client.DeleteAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares/{recipient}");
            Assert.That(revoke.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        }

        [Test]
        public async Task RestoreFromTrashReturnsSharedFolderToRecipient()
        {
            string ownerToken = await LoginAsync();
            SetBearerToken(ownerToken);
            await CreateMemberAsync("share-restore");
            SetBearerToken(ownerToken);
            NodeDto folder = await CreateFolderAsync((await GetRootAsync()).Id, "restore-shared");
            await GrantAsync(folder.Id, "share-restore");
            using HttpResponseMessage trash = await _client!.DeleteAsync($"/api/v1/layouts/nodes/{folder.Id}");
            Assert.That(trash.IsSuccessStatusCode, Is.True);

            string recipientToken = await LoginAsync("share-restore", "UserPass_123");
            SetBearerToken(recipientToken);
            using HttpResponseMessage hidden = await _client.GetAsync($"/api/v1/layouts/nodes/{folder.Id}");
            Assert.That(hidden.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            SetBearerToken(ownerToken);
            using HttpResponseMessage restore = await _client.PostAsJsonAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/restore",
                new RestoreItemRequestDto());
            Assert.That(restore.IsSuccessStatusCode, Is.True);

            SetBearerToken(recipientToken);
            using HttpResponseMessage visible = await _client.GetAsync($"/api/v1/layouts/nodes/{folder.Id}");
            Assert.That(visible.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            NodeUserShareDto[] shared = await _client.GetFromJsonAsync<NodeUserShareDto[]>(
                "/api/v1/layouts/shared-with-me") ?? [];
            Assert.That(shared.Any(item => item.NodeId == folder.Id), Is.True);
        }

        [Test]
        public async Task RecipientCanLeaveWithoutRemovingAnotherRecipient()
        {
            string ownerToken = await LoginAsync();
            SetBearerToken(ownerToken);
            Guid first = await CreateMemberAsync("share-first");
            Guid second = await CreateMemberAsync("share-second");
            SetBearerToken(ownerToken);
            NodeDto folder = await CreateFolderAsync((await GetRootAsync()).Id, "multi-recipient");
            await GrantAsync(folder.Id, "share-first");
            await GrantAsync(folder.Id, "share-second");

            string firstToken = await LoginAsync("share-first", "UserPass_123");
            SetBearerToken(firstToken);
            using HttpResponseMessage other = await _client!.DeleteAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares/{second}");
            Assert.That(other.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            using HttpResponseMessage leave = await _client.DeleteAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares/{first}");
            Assert.That(leave.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

            string secondToken = await LoginAsync("share-second", "UserPass_123");
            SetBearerToken(secondToken);
            NodeUserShareDto[] shared = await _client.GetFromJsonAsync<NodeUserShareDto[]>(
                "/api/v1/layouts/shared-with-me") ?? [];
            Assert.That(shared.Any(item => item.NodeId == folder.Id), Is.True);
        }

        [Test]
        public async Task GrantRejectsInvalidTargetsAndDuplicateLeavesOneRow()
        {
            string ownerToken = await LoginAsync();
            SetBearerToken(ownerToken);
            Guid recipient = await CreateMemberAsync("share-rejected");
            SetBearerToken(ownerToken);
            NodeDto root = await GetRootAsync();
            NodeDto folder = await CreateFolderAsync(root.Id, "grant-target");

            using HttpResponseMessage first = await _client!.PutAsJsonAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares", new { username = "share-rejected", permission = "Viewer" });
            using HttpResponseMessage second = await _client.PutAsJsonAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares", new { username = " SHARE-REJECTED ", permission = "Viewer" });
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            NodeUserShareDto[] rows = await _client.GetFromJsonAsync<NodeUserShareDto[]>(
                $"/api/v1/layouts/nodes/{folder.Id}/shares") ?? [];
            Assert.That(rows.Count(row => row.UserId == recipient), Is.EqualTo(1));

            using HttpResponseMessage self = await _client.PutAsJsonAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares", new { username = "testuser", permission = "Viewer" });
            using HttpResponseMessage empty = await _client.PutAsJsonAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares", new { username = " ", permission = "Viewer" });
            Assert.That(self.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(empty.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            using HttpResponseMessage rootGrant = await _client.PutAsJsonAsync(
                $"/api/v1/layouts/nodes/{root.Id}/shares", new { username = "share-rejected", permission = "Viewer" });
            using HttpResponseMessage unknown = await _client.PutAsJsonAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares", new { username = "missing-user", permission = "Viewer" });
            NodeDto trashed = await CreateFolderAsync(root.Id, "grant-trashed");
            using HttpResponseMessage trashDelete = await _client.DeleteAsync($"/api/v1/layouts/nodes/{trashed.Id}");
            trashDelete.EnsureSuccessStatusCode();
            using HttpResponseMessage trashGrant = await _client.PutAsJsonAsync(
                $"/api/v1/layouts/nodes/{trashed.Id}/shares", new { username = "share-rejected", permission = "Viewer" });
            await CreateMemberAsync("grant-other-owner");
            await SignInAsync("grant-other-owner");
            NodeDto otherFolder = await CreateFolderAsync((await GetRootAsync()).Id, "other-folder");
            await SignInAsync("testuser", "testpassword");
            using HttpResponseMessage otherGrant = await _client.PutAsJsonAsync(
                $"/api/v1/layouts/nodes/{otherFolder.Id}/shares", new { username = "share-rejected", permission = "Viewer" });
            Assert.Multiple(() =>
            {
                Assert.That(rootGrant.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(trashGrant.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(otherGrant.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            });
        }

        [Test]
        public async Task OwnerListsOnlyGrantsForOwnActiveFolders()
        {
            Guid recipient = await CreateMemberAsync("granted-recipient");
            NodeDto root = await GetRootAsync();
            NodeDto folder = await CreateFolderAsync(root.Id, "granted-folder");
            NodeDto trashed = await CreateFolderAsync(root.Id, "granted-trashed");
            await GrantAsync(folder.Id, "granted-recipient");
            await GrantAsync(trashed.Id, "granted-recipient");
            using HttpResponseMessage trash = await _client!.DeleteAsync($"/api/v1/layouts/nodes/{trashed.Id}");
            trash.EnsureSuccessStatusCode();

            NodeUserShareDto[] granted = await ReadGrantedAsync();
            Assert.That(granted.Where(share => share.UserId == recipient).Select(share => share.NodeId), Is.EqualTo(new[] { folder.Id }));

            await SignInAsync("granted-recipient");
            Assert.That(await ReadGrantedAsync(), Is.Empty);
        }

        [Test]
        public async Task SharedLinksDescribeTheirTargetsAndRights()
        {
            await SignInAsync(AdministratorUsername, AdministratorPassword);
            NodeDto folder = await CreateFolderAsync((await GetRootAsync()).Id, "described-folder");
            NodeFileManifestDto file = await UploadTextFileAsync(folder, "described.txt", "described");
            await _client!.GetStringAsync($"/api/v1/layouts/nodes/{folder.Id}/share-link?allowUpload=true&hideFolderContent=true");
            await _client.GetStringAsync($"/api/v1/files/{file.Id}/download-link?deleteAfterUse=true");

            using HttpResponseMessage rename = await _client.PatchAsJsonAsync(
                $"/api/v1/files/{file.Id}/rename", new { name = "renamed.txt" });
            rename.EnsureSuccessStatusCode();

            using JsonDocument response = JsonDocument.Parse(await _client.GetStringAsync("/api/v1/share-links"));
            Dictionary<Guid, JsonElement> links = response.RootElement.GetProperty("links").EnumerateArray()
                .ToDictionary(link => link.GetProperty("targetId").GetGuid());
            Assert.Multiple(() =>
            {
                Assert.That(links[folder.Id].GetProperty("allowUpload").GetBoolean(), Is.True);
                Assert.That(links[folder.Id].GetProperty("hideFolderContent").GetBoolean(), Is.True);
                Assert.That(links[folder.Id].GetProperty("deleteAfterUse").GetBoolean(), Is.False);
                Assert.That(links[file.Id].GetProperty("deleteAfterUse").GetBoolean(), Is.True);
                Assert.That(links[file.Id].GetProperty("allowUpload").GetBoolean(), Is.False);
                Assert.That(links[file.Id].GetProperty("name").GetString(), Is.EqualTo("renamed.txt"));
                Assert.That(links[file.Id].GetProperty("sharedName").GetString(), Is.EqualTo("described.txt"));
                Assert.That(links[folder.Id].GetProperty("sharedName").GetString(), Is.EqualTo(folder.Name));
            });
        }

        [Test]
        public async Task RecipientIsNotifiedOnceForEachNewGrant()
        {
            Guid recipient = await CreateMemberAsync("share-notified");
            NodeDto folder = await CreateFolderAsync((await GetRootAsync()).Id, "notified-folder");

            await GrantAsync(folder.Id, "share-notified");
            await GrantAsync(folder.Id, "share-notified");
            List<Notification> received = await ReadFolderNotificationsAsync(recipient);
            Assert.That(received, Has.Count.EqualTo(1));
            Assert.Multiple(() =>
            {
                Assert.That(received[0].Metadata["nodeId"], Is.EqualTo(folder.Id.ToString()));
                Assert.That(received[0].Metadata["name"], Is.EqualTo("notified-folder"));
                Assert.That(received[0].Metadata["username"], Is.EqualTo(AdministratorUsername));
                Assert.That(received[0].Content, Does.Contain("notified-folder"));
            });

            using HttpResponseMessage revoke = await _client!.DeleteAsync(
                $"/api/v1/layouts/nodes/{folder.Id}/shares/{recipient}");
            revoke.EnsureSuccessStatusCode();
            await GrantAsync(folder.Id, "share-notified");
            Assert.That(await ReadFolderNotificationsAsync(recipient), Has.Count.EqualTo(2));
        }

        [Test]
        public async Task FailedNotificationDoesNotFailTheGrant()
        {
            Guid recipient = await CreateMemberAsync("share-unnotified");
            NodeDto folder = await CreateFolderAsync((await GetRootAsync()).Id, "unnotified-folder");
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            Guid owner = await database.Nodes.Where(node => node.Id == folder.Id).Select(node => node.OwnerId).SingleAsync();
            GrantNodeUserShareRequestHandler handler = new(
                database,
                scope.ServiceProvider.GetRequiredService<ILayoutMutationGate>(),
                scope.ServiceProvider.GetRequiredService<ILayoutService>(),
                scope.ServiceProvider.GetRequiredService<IMediator>(),
                scope.ServiceProvider.GetRequiredService<IDatabaseIntegrityVerifier>(),
                new RecordingNotificationsProvider { ThrowOnNotification = true },
                scope.ServiceProvider.GetRequiredService<CommittedMutationEffects>(),
                NullLogger<GrantNodeUserShareRequestHandler>.Instance);

            NodeUserShareDto share = await handler.Handle(
                new GrantNodeUserShareRequest(
                    owner,
                    folder.Id,
                    "share-unnotified",
                    NodeUserSharePermission.Viewer),
                CancellationToken.None);

            Assert.That(share.UserId, Is.EqualTo(recipient));
            Assert.That(await database.NodeUserShares.AnyAsync(item => item.Id == share.Id), Is.True);
        }

        [Test]
        public async Task ArchiveCombinesOwnAndSharedItemsButRejectsInaccessibleOnes()
        {
            string ownerToken = await LoginAsync();
            SetBearerToken(ownerToken);
            Guid recipient = await CreateMemberAsync("share-archive");
            SetBearerToken(ownerToken);
            NodeDto ownerRoot = await GetRootAsync();
            NodeDto sharedFolder = await CreateFolderAsync(ownerRoot.Id, "archive-shared");
            NodeFileManifestDto sharedFile = await UploadTextFileAsync(sharedFolder, "archive.txt", "archive content");
            NodeDto privateFolder = await CreateFolderAsync(ownerRoot.Id, "archive-private");
            await GrantAsync(sharedFolder.Id, "share-archive");

            Guid otherOwner = await CreateMemberAsync("archive-other");
            await SignInAsync("archive-other");
            NodeDto otherFolder = await CreateFolderAsync((await GetRootAsync()).Id, "other-owner");
            await SignInAsync("testuser", "testpassword");
            string recipientToken = await LoginAsync("share-archive", "UserPass_123");
            SetBearerToken(recipientToken);
            NodeDto recipientFolder = await CreateFolderAsync((await GetRootAsync()).Id, "recipient-own");
            NodeFileManifestDto recipientFile = await UploadTextFileAsync(recipientFolder, "own.txt", "own content");

            using HttpResponseMessage valid = await _client!.PostAsJsonAsync(
                "/api/v1/archives/download-link",
                new { fileIds = new[] { sharedFile.Id }, nodeIds = new[] { sharedFolder.Id } });
            Assert.That(valid.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            ArchiveDownloadLinkDto link = (await valid.Content.ReadFromJsonAsync<ArchiveDownloadLinkDto>())!;
            byte[] archiveBytes = await _client.GetByteArrayAsync(link.Url);
            using ZipArchive archive = new(new MemoryStream(archiveBytes), ZipArchiveMode.Read);
            ZipArchiveEntry fileEntry = archive.GetEntry("archive.txt")!;
            using StreamReader reader = new(fileEntry.Open(), Encoding.UTF8);
            Assert.That(await reader.ReadToEndAsync(), Is.EqualTo("archive content"));

            using HttpResponseMessage mixedOwners = await _client.PostAsJsonAsync(
                "/api/v1/archives/download-link",
                new { nodeIds = new[] { sharedFolder.Id, otherFolder.Id } });
            using HttpResponseMessage ownAndShared = await _client.PostAsJsonAsync(
                "/api/v1/archives/download-link",
                new { fileIds = new[] { recipientFile.Id }, nodeIds = new[] { sharedFolder.Id, recipientFolder.Id } });
            using HttpResponseMessage sharedAndPrivate = await _client.PostAsJsonAsync(
                "/api/v1/archives/download-link",
                new { nodeIds = new[] { sharedFolder.Id, privateFolder.Id } });
            Assert.That(mixedOwners.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(ownAndShared.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            ArchiveDownloadLinkDto combinedLink = (await ownAndShared.Content.ReadFromJsonAsync<ArchiveDownloadLinkDto>())!;
            using ZipArchive combined = new(
                new MemoryStream(await _client.GetByteArrayAsync(combinedLink.Url)), ZipArchiveMode.Read);
            Assert.That(combined.Entries.Select(entry => entry.FullName), Is.EquivalentTo(new[]
            {
                "own.txt", "archive-shared/", "archive-shared/archive.txt", "recipient-own/",
            }));
            Assert.That(sharedAndPrivate.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(otherOwner, Is.Not.EqualTo(recipient));
        }

        [Test]
        public async Task BatchedSharedAccessUsesDepthQueriesForLargeSelectionsAndBranches()
        {
            Guid ownerId = await CreateMemberAsync("batch-access-owner");
            await SignInAsync("batch-access-owner");
            NodeDto root = await GetRootAsync();
            NodeDto branch = await CreateFolderAsync(root.Id, "branch");
            NodeDto level2 = await CreateFolderAsync(branch.Id, "level-2");
            NodeDto level3 = await CreateFolderAsync(level2.Id, "level-3");
            List<Guid> siblings = [];
            for (int index = 0; index < 40; index++)
            {
                siblings.Add((await CreateFolderAsync(level3.Id, $"sibling-{index}")).Id);
            }

            NodeDto otherBranch = await CreateFolderAsync(root.Id, "other-branch");
            NodeDto otherLevel2 = await CreateFolderAsync(otherBranch.Id, "level-2");
            NodeDto otherLevel3 = await CreateFolderAsync(otherLevel2.Id, "level-3");
            List<Guid> otherSiblings = [];
            for (int index = 0; index < 20; index++)
            {
                otherSiblings.Add((await CreateFolderAsync(otherLevel3.Id, $"other-sibling-{index}")).Id);
            }

            Guid recipientId = await CreateMemberAsync("batch-access-recipient");
            await SignInAsync("batch-access-owner");
            await GrantAsync(branch.Id, "batch-access-recipient");
            await GrantAsync(otherBranch.Id, "batch-access-recipient");

            (IReadOnlyDictionary<Guid, NodeAccess> small, int smallCommands) =
                await CountBatchedAccessAsync(recipientId, siblings.Take(2).ToArray());
            (IReadOnlyDictionary<Guid, NodeAccess> large, int largeCommands) =
                await CountBatchedAccessAsync(recipientId, siblings);
            (_, int branchCommands) = await CountBatchedAccessAsync(
                recipientId, siblings.Take(20).Concat(otherSiblings.Take(20)).ToArray());

            Assert.Multiple(() =>
            {
                Assert.That(small.Count, Is.EqualTo(2));
                Assert.That(large.Count, Is.EqualTo(40));
                Assert.That(largeCommands, Is.EqualTo(smallCommands));
                Assert.That(branchCommands, Is.EqualTo(smallCommands));
            });
        }

        [Test]
        public async Task BatchedSharedAccessUsesUppermostGrantForEveryNestedNode()
        {
            Guid ownerId = await CreateMemberAsync("batch-grant-owner");
            await SignInAsync("batch-grant-owner");
            NodeDto root = await GetRootAsync();
            NodeDto upper = await CreateFolderAsync(root.Id, "upper");
            NodeDto nested = await CreateFolderAsync(upper.Id, "nested");
            NodeDto first = await CreateFolderAsync(nested.Id, "first");
            NodeDto second = await CreateFolderAsync(nested.Id, "second");
            Guid recipientId = await CreateMemberAsync("batch-grant-recipient");
            await SignInAsync("batch-grant-owner");
            await GrantAsync(upper.Id, "batch-grant-recipient");
            await GrantAsync(nested.Id, "batch-grant-recipient");

            (IReadOnlyDictionary<Guid, NodeAccess> accesses, _) = await CountBatchedAccessAsync(
                recipientId, [first.Id, second.Id]);
            Assert.That(accesses.Values.Select(access => access.SharedRootId),
                Is.EqualTo(new[] { upper.Id, upper.Id }));
            _ = ownerId;
        }

        [Test]
        public async Task ViewerCannotMutateOrCreateLinksForSharedItems()
        {
            Guid ownerId = await CreateMemberAsync("catalogue-owner");
            await SignInAsync("catalogue-owner");
            PrivateUserData foreign = await CreatePrivateDataAsync(ownerId);
            await CreateMemberAsync("catalogue-viewer");
            await SignInAsync("catalogue-owner");
            await GrantAsync(foreign.Folder.Id, "catalogue-viewer");

            await SignInAsync("catalogue-viewer");
            NodeDto ownFolder = await CreateFolderAsync((await GetRootAsync()).Id, "viewer-own");
            NodeFileManifestDto ownFile = await UploadTextFileAsync(ownFolder, "viewer.txt", "viewer content");
            string ownChunkHash = await UploadChunkAndGetHashAsync("viewer chunk");
            IReadOnlyList<ForeignAccessCase> cases = ForeignAccessCases.Create(foreign, ownFolder, ownFile, ownChunkHash);
            await ConfirmRecentFactorAsync();

            HashSet<EndpointKey> readableRoutes =
            [
                new("GET", "api/v1/layouts/nodes/{nodeId:guid}"),
                new("GET", "api/v1/layouts/nodes/{nodeId:guid}/ancestors"),
                new("GET", "api/v1/layouts/nodes/{nodeId:guid}/children"),
                new("GET", "api/v1/layouts/nodes/{nodeId:guid}/children/stats"),
                new("GET", "api/v1/layouts/nodes/{nodeId:guid}/stats"),
                new("GET", "api/v1/files/{nodeFileId:guid}/content"),
                new("POST", "api/v1/files/{nodeFileId:guid}/download-token"),
                new("POST", "api/v1/files/{nodeFileId:guid}/copy"),
                new("POST", "api/v1/layouts/nodes/{nodeId:guid}/copy"),
                new("POST", "api/v1/archives/download-link"),
            ];
            HashSet<EndpointKey> editorRoutes =
            [
                new("PUT", "api/v1/layouts/nodes"),
                new("POST", "api/v1/files/from-chunks"),
                new("PATCH", "api/v1/files/{nodeFileId:guid}/update-content"),
                new("PATCH", "api/v1/files/{nodeFileId:guid}/rename"),
                new("PATCH", "api/v1/files/{nodeFileId:guid}/move"),
                new("PATCH", "api/v1/files/{nodeFileId:guid}/metadata"),
                new("POST", "api/v1/files/{nodeFileId:guid}/copy"),
                new("POST", "api/v1/layouts/nodes/{nodeId:guid}/copy"),
                new("DELETE", "api/v1/files/{nodeFileId:guid}"),
                new("PATCH", "api/v1/layouts/nodes/{nodeId:guid}/rename"),
                new("PATCH", "api/v1/layouts/nodes/{nodeId:guid}/move"),
                new("PATCH", "api/v1/layouts/nodes/{nodeId:guid}/metadata/bulk"),
                new("PATCH", "api/v1/layouts/nodes/{nodeId:guid}/metadata"),
                new("DELETE", "api/v1/layouts/nodes/{nodeId:guid}"),
                new("POST", "api/v1/layouts/nodes/{nodeId:guid}/sibling-names"),
                new("POST", "api/v1/items/delete"),
            ];
            string[] sharedPaths =
            [
                $"/api/v1/layouts/nodes/{foreign.Folder.Id}",
                $"/api/v1/files/{foreign.File.Id}",
            ];
            bool IsAllowed(ForeignAccessCase item) =>
                readableRoutes.Contains(item.Endpoint)
                && (item.Body is CreateArchiveDownloadLinkRequest
                    || sharedPaths.Any(path => item.Path.StartsWith(path, StringComparison.Ordinal)));

            bool TargetsShared(ForeignAccessCase item)
            {
                if (sharedPaths.Any(path => item.Path.StartsWith(path, StringComparison.Ordinal)))
                {
                    return true;
                }

                return item.Body switch
                {
                    CopyItemRequestDto copy => copy.ParentId == foreign.Folder.Id,
                    MoveFileRequestDto moveFile => moveFile.ParentId == foreign.Folder.Id,
                    MoveNodeRequestDto moveNode => moveNode.ParentId == foreign.Folder.Id,
                    CreateNodeRequestDto createNode => createNode.ParentId == foreign.Folder.Id,
                    CreateFileFromChunksRequestDto createFile => createFile.NodeId == foreign.Folder.Id,
                    BatchItemsRequestDto batch => batch.Items.Any(item =>
                        item.Id == foreign.Folder.Id || item.Id == foreign.File.Id),
                    _ => false,
                };
            }

            HttpStatusCode ExpectedStatus(ForeignAccessCase item)
            {
                if (IsAllowed(item))
                {
                    return HttpStatusCode.OK;
                }

                if (TargetsShared(item) && editorRoutes.Contains(item.Endpoint))
                {
                    return HttpStatusCode.Forbidden;
                }

                return item.Expected;
            }

            Assert.That(cases.Where(IsAllowed).Select(item => item.Endpoint).ToHashSet(), Is.EquivalentTo(readableRoutes));
            await AssertForeignAccessCasesAsync(
                foreign,
                cases,
                ExpectedStatus,
                IsAllowed);
        }

        [Test]
        public async Task PermanentDeletionRemovesShareRows()
        {
            string ownerToken = await LoginAsync();
            SetBearerToken(ownerToken);
            Guid recipient = await CreateMemberAsync("share-cleanup-recipient");
            SetBearerToken(ownerToken);
            NodeDto root = await GetRootAsync();
            NodeDto direct = await CreateFolderAsync(root.Id, "direct-delete");
            await GrantAsync(direct.Id, "share-cleanup-recipient");
            using HttpResponseMessage directDelete = await _client!.DeleteAsync(
                $"/api/v1/layouts/nodes/{direct.Id}?skipTrash=true");
            Assert.That(directDelete.IsSuccessStatusCode, Is.True);

            NodeDto batch = await CreateFolderAsync(root.Id, "batch-delete");
            await GrantAsync(batch.Id, "share-cleanup-recipient");
            using HttpResponseMessage batchDelete = await _client.PostAsJsonAsync(
                "/api/v1/items/delete",
                new BatchItemsRequestDto
                {
                    Items = [new BatchItemRequestDto { Id = batch.Id, Kind = BatchItemKind.Folder }],
                    SkipTrash = true,
                });
            Assert.That(batchDelete.IsSuccessStatusCode, Is.True);

            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            Assert.That(await database.NodeUserShares.AnyAsync(share => share.UserId == recipient), Is.False);
        }

        [Test]
        public async Task PermanentDeletionOfSharedSubfoldersRemovesRowsDirectlyAndFromTrash()
        {
            string ownerToken = await LoginAsync();
            SetBearerToken(ownerToken);
            await CreateMemberAsync("share-subfolder-cleanup");
            SetBearerToken(ownerToken);
            NodeDto root = await GetRootAsync();
            NodeDto directParent = await CreateFolderAsync(root.Id, "direct-parent");
            NodeDto directChild = await CreateFolderAsync(directParent.Id, "direct-child");
            await GrantAsync(directChild.Id, "share-subfolder-cleanup");
            using HttpResponseMessage direct = await _client!.DeleteAsync(
                $"/api/v1/layouts/nodes/{directParent.Id}?skipTrash=true");
            Assert.That(direct.IsSuccessStatusCode, Is.True);

            NodeDto trashParent = await CreateFolderAsync(root.Id, "trash-parent");
            NodeDto trashChild = await CreateFolderAsync(trashParent.Id, "trash-child");
            await GrantAsync(trashChild.Id, "share-subfolder-cleanup");
            using HttpResponseMessage trash = await _client.DeleteAsync($"/api/v1/layouts/nodes/{trashParent.Id}");
            Assert.That(trash.IsSuccessStatusCode, Is.True);
            using HttpResponseMessage emptyTrash = await _client.PostAsJsonAsync(
                "/api/v1/items/delete",
                new BatchItemsRequestDto
                {
                    Items = [new BatchItemRequestDto { Id = trashParent.Id, Kind = BatchItemKind.Folder }],
                    SkipTrash = true,
                });
            Assert.That(emptyTrash.IsSuccessStatusCode, Is.True);

            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            Assert.That(await database.NodeUserShares.AnyAsync(), Is.False);
        }

        [Test]
        public async Task UserDeletionRemovesOwnedAndReceivedShareRows()
        {
            string adminToken = await LoginAsync();
            SetBearerToken(adminToken);
            Guid recipient = await CreateMemberAsync("share-user-delete-recipient");
            Guid owner = await CreateMemberAsync("share-user-delete-owner");
            await SignInAsync("share-user-delete-owner");
            NodeDto ownerFolder = await CreateFolderAsync((await GetRootAsync()).Id, "owned-share");
            await GrantAsync(ownerFolder.Id, "share-user-delete-recipient");

            SetBearerToken(adminToken);
            using HttpResponseMessage ownerDelete = await _client!.DeleteAsync($"/api/v1/users/{owner}");
            Assert.That(ownerDelete.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

            SetBearerToken(adminToken);
            NodeDto recipientFolder = await CreateFolderAsync((await GetRootAsync()).Id, "recipient-share");
            await GrantAsync(recipientFolder.Id, "share-user-delete-recipient");
            using HttpResponseMessage recipientDelete = await _client.DeleteAsync($"/api/v1/users/{recipient}");
            Assert.That(recipientDelete.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            Assert.That(await database.NodeUserShares.AnyAsync(share => share.UserId == recipient || share.Node.OwnerId == owner), Is.False);
        }

        private async Task<NodeUserShareDto[]> ReadGrantedAsync()
            => await _client!.GetFromJsonAsync<NodeUserShareDto[]>("/api/v1/layouts/shared-by-me") ?? [];

        private async Task<List<Notification>> ReadFolderNotificationsAsync(Guid userId)
        {
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            List<Notification> notifications = await database.Notifications
                .AsNoTracking()
                .Where(notification => notification.UserId == userId)
                .ToListAsync();
            return notifications.Where(notification => notification.Metadata.ContainsKey("nodeId")).ToList();
        }

        private async Task<NodeFileManifestDto> UploadVideoAsync(NodeDto parent)
        {
            byte[] content = await File.ReadAllBytesAsync(Path.Combine(
                AppContext.BaseDirectory,
                "Fixtures",
                "short-video.mkv"));
            string hash = Hasher.ToHexStringHash(Hasher.HashData(content));
            using HttpResponseMessage chunk = await UploadRawChunkAsync(content, hash);
            chunk.EnsureSuccessStatusCode();
            using HttpResponseMessage created = await _client!.PostAsJsonAsync(
                "/api/v1/files/from-chunks",
                new CreateFileFromChunksRequestDto
                {
                    ChunkHashes = [hash],
                    Name = "shared-video.mkv",
                    ContentType = "video/x-matroska",
                    Hash = hash,
                    NodeId = parent.Id,
                });
            created.EnsureSuccessStatusCode();
            NodeContentDto listing = (await _client.GetFromJsonAsync<NodeContentDto>(
                $"/api/v1/layouts/nodes/{parent.Id}/children"))!;
            return listing.Files.Single(file => file.Name == "shared-video.mkv");
        }

        private static string FirstHlsUrl(string playlist)
            => playlist.Split('\n').First(line => line.StartsWith("/api/", StringComparison.Ordinal));

        private async Task<(IReadOnlyDictionary<Guid, NodeAccess> Accesses, int Commands)> CountBatchedAccessAsync(
            Guid actorId,
            IReadOnlyCollection<Guid> nodeIds)
        {
            List<string> commands = [];
            await using CottonDbContext counted = CreateIsolatedDbContext(
                options => options.LogTo(commands.Add, [RelationalEventId.CommandExecuted]));
            IDatabaseIntegrityVerifier verifier = _factory!.Services
                .GetRequiredService<IDatabaseIntegrityVerifier>();
            ResolveNodesAccessQueryHandler handler = new(counted, verifier);
            IReadOnlyDictionary<Guid, NodeAccess> accesses = await handler.Handle(
                new ResolveNodesAccessQuery(actorId, nodeIds), CancellationToken.None);
            return (accesses, commands.Count);
        }
    }
}
