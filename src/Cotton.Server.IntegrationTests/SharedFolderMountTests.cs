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
    public class SharedFolderMountTests : UserAccessTestBase
    {
        private const string Owner = "mount-owner";
        private const string Recipient = "mount-recipient";

        private NodeDto _ownerRoot = null!;
        private NodeDto _shared = null!;
        private NodeDto _recipientRoot = null!;
        private NodeDto _target = null!;

        [SetUp]
        public async Task ShareFolderAsync()
        {
            await CreateMemberAsync(Owner);
            await CreateMemberAsync(Recipient);
            await SignInAsync(Owner);
            _ownerRoot = await GetRootAsync();
            _shared = await CreateFolderAsync(_ownerRoot.Id, "photos");
            await GrantAsync(_shared.Id, Recipient);
            await SignInAsync(Recipient);
            _recipientRoot = await GetRootAsync();
            _target = await CreateFolderAsync(_recipientRoot.Id, "target");
        }

        [Test]
        public async Task NewFolderAppearsInTheRootOnceAndStaysWhereTheRecipientPutsIt()
        {
            ReceivedNodeShareDto received = await ReadReceivedAsync();
            Assert.Multiple(() =>
            {
                Assert.That(received.MountParentId, Is.EqualTo(_recipientRoot.Id));
                Assert.That(received.MountName, Is.EqualTo("photos"));
            });

            await MountAsync(_target.Id);
            await GrantAgainAsync(NodeUserSharePermission.Editor);
            Assert.That((await ReadReceivedAsync()).MountParentId, Is.EqualTo(_target.Id));

            (await UnmountAsync()).EnsureSuccessStatusCode();
            await GrantAgainAsync(NodeUserSharePermission.Viewer);
            Assert.That((await ReadReceivedAsync()).MountParentId, Is.Null);
        }

        [Test]
        public async Task NewFolderGetsAFreeNameInTheRoot()
        {
            await CreateFolderAsync(_recipientRoot.Id, "music");
            await SignInAsync(Owner);
            NodeDto music = await CreateFolderAsync(_ownerRoot.Id, "music");
            await GrantAsync(music.Id, Recipient);
            await SignInAsync(Recipient);
            ReceivedNodeShareDto[] received = (await _client!
                .GetFromJsonAsync<ReceivedNodeShareDto[]>("/api/v1/layouts/shared-with-me"))!;
            Assert.That(received.Single(item => item.NodeId == music.Id).MountName, Is.EqualTo("music (1)"));
        }

        [Test]
        public async Task MountedFolderCanBeRenamedMovedAndRemovedWithoutChangingTheOriginal()
        {
            ReceivedNodeShareDto mounted = await MountAsync(_target.Id);
            Assert.Multiple(() =>
            {
                Assert.That(mounted.MountParentId, Is.EqualTo(_target.Id));
                Assert.That(mounted.MountName, Is.EqualTo("photos"));
                Assert.That(mounted.NodeCreatedAt, Is.EqualTo(_shared.CreatedAt).Within(TimeSpan.FromMilliseconds(1)));
            });

            await MountAsync(_target.Id, " family ");
            await MountAsync(_recipientRoot.Id);
            ReceivedNodeShareDto received = await ReadReceivedAsync();
            Assert.Multiple(() =>
            {
                Assert.That(received.MountParentId, Is.EqualTo(_recipientRoot.Id));
                Assert.That(received.MountName, Is.EqualTo("family"));
                Assert.That(received.NodeName, Is.EqualTo("photos"));
            });
            Assert.That((await ReadChildrenAsync(_recipientRoot.Id)).Nodes.Select(node => node.Id),
                Is.EqualTo(new[] { _target.Id }));

            (await UnmountAsync()).EnsureSuccessStatusCode();
            Assert.That((await UnmountAsync()).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            received = await ReadReceivedAsync();
            Assert.Multiple(() =>
            {
                Assert.That(received.MountParentId, Is.Null);
                Assert.That(received.MountName, Is.Null);
            });
            Assert.That((await ReadChildrenAsync(_shared.Id)).Node.Name, Is.EqualTo("photos"));
        }

        [Test]
        public async Task OccupiedNamesGetNumbersUnlessTheNameIsChosen()
        {
            await CreateFolderAsync(_target.Id, "Photos");
            await UploadTextFileAsync(_target, "taken", "file");
            Assert.That((await MountAsync(_target.Id)).MountName, Is.EqualTo("photos (1)"));
            Assert.That((await MountAsync(_target.Id)).MountName, Is.EqualTo("photos (1)"));

            await SignInAsync(Owner);
            NodeDto archive = await CreateFolderAsync(_ownerRoot.Id, "archive");
            NodeDto second = await CreateFolderAsync(archive.Id, "photos (1)");
            await GrantAsync(second.Id, Recipient);
            await SignInAsync(Recipient);
            using HttpResponseMessage secondMount = await SendMountAsync(second.Id, _target.Id, name: null);
            secondMount.EnsureSuccessStatusCode();
            Assert.That((await secondMount.Content.ReadFromJsonAsync<ReceivedNodeShareDto>())!.MountName,
                Is.EqualTo("photos (1) (1)"));

            foreach (string name in new[] { "PHOTOS", "Taken", "Photos (1) (1)" })
            {
                using HttpResponseMessage conflict = await SendMountAsync(_shared.Id, _target.Id, name);
                Assert.That(conflict.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), name);
            }
            using HttpResponseMessage invalid = await SendMountAsync(_shared.Id, _target.Id, "a/b");
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }

        [Test]
        public async Task OnlyReceivedFoldersCanBeMountedAndOnlyInOwnFolders()
        {
            await SignInAsync(Owner);
            NodeDto nested = await CreateFolderAsync(_shared.Id, "nested");
            NodeDto hidden = await CreateFolderAsync(_ownerRoot.Id, "hidden");
            using HttpResponseMessage own = await SendMountAsync(_shared.Id, _ownerRoot.Id, name: null);
            await SignInAsync(Recipient);
            NodeDto trashed = await CreateFolderAsync(_recipientRoot.Id, "trashed");
            (await _client!.DeleteAsync($"/api/v1/layouts/nodes/{trashed.Id}")).EnsureSuccessStatusCode();

            using HttpResponseMessage nestedMount = await SendMountAsync(nested.Id, _target.Id, name: null);
            using HttpResponseMessage hiddenMount = await SendMountAsync(hidden.Id, _target.Id, name: null);
            using HttpResponseMessage foreignParent = await SendMountAsync(_shared.Id, _shared.Id, name: null);
            using HttpResponseMessage trashedParent = await SendMountAsync(_shared.Id, trashed.Id, name: null);
            Assert.Multiple(() =>
            {
                Assert.That(own.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(nestedMount.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(hiddenMount.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(foreignParent.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(trashedParent.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            });
        }

        [Test]
        public async Task OwnerDoesNotSeeWhereTheFolderIsMounted()
        {
            await MountAsync(_target.Id, "private name");
            await SignInAsync(Owner);
            foreach (string path in new[] { "shared-by-me", $"nodes/{_shared.Id}/shares" })
            {
                string body = await _client!.GetStringAsync($"/api/v1/layouts/{path}");
                Assert.Multiple(() =>
                {
                    Assert.That(body, Does.Contain(Recipient));
                    Assert.That(body, Does.Not.Contain("private name"));
                    Assert.That(body, Does.Not.Contain(_target.Id.ToString()));
                });
            }
        }

        [Test]
        public async Task ChangedPermissionKeepsTheMountAndRevocationRemovesIt()
        {
            await MountAsync(_target.Id, "kept");
            await SignInAsync(Owner);
            await GrantAsync(_shared.Id, Recipient, NodeUserSharePermission.Editor);
            await SignInAsync(Recipient);
            ReceivedNodeShareDto received = await ReadReceivedAsync();
            Assert.Multiple(() =>
            {
                Assert.That(received.Permission, Is.EqualTo(NodeUserSharePermission.Editor));
                Assert.That(received.MountName, Is.EqualTo("kept"));
            });

            await SignInAsync(Owner);
            (await _client!.DeleteAsync($"/api/v1/layouts/nodes/{_shared.Id}/shares/{received.UserId}"))
                .EnsureSuccessStatusCode();
            await GrantAsync(_shared.Id, Recipient);
            await SignInAsync(Recipient);
            Assert.That((await ReadReceivedAsync()).MountParentId, Is.EqualTo(_recipientRoot.Id));
        }

        [Test]
        public async Task DeletingTheOwnFolderHidesTheMountAndKeepsAccess([Values] bool batch)
        {
            await MountAsync(_target.Id);
            using HttpResponseMessage onlyIfEmpty = await _client!.DeleteAsync(
                $"/api/v1/layouts/nodes/{_target.Id}?skipTrash=true&onlyIfEmpty=true");
            Assert.That(onlyIfEmpty.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            (await _client.DeleteAsync($"/api/v1/layouts/nodes/{_target.Id}")).EnsureSuccessStatusCode();
            Assert.That((await ReadReceivedAsync()).MountParentId, Is.Null);
            (await _client.PostAsync($"/api/v1/layouts/nodes/{_target.Id}/restore", content: null))
                .EnsureSuccessStatusCode();
            Assert.That((await ReadReceivedAsync()).MountParentId, Is.EqualTo(_target.Id));

            if (batch)
            {
                (await _client.PostAsJsonAsync("/api/v1/items/delete", new BatchItemsRequestDto
                {
                    Items = [new BatchItemRequestDto { Id = _target.Id, Kind = BatchItemKind.Folder }],
                    SkipTrash = true,
                })).EnsureSuccessStatusCode();
            }
            else
            {
                (await _client.DeleteAsync($"/api/v1/layouts/nodes/{_target.Id}?skipTrash=true"))
                    .EnsureSuccessStatusCode();
            }

            await using CottonDbContext database = CreateIsolatedDbContext();
            NodeUserShare share = await database.NodeUserShares.AsNoTracking().SingleAsync();
            Assert.Multiple(() =>
            {
                Assert.That(share.MountParentId, Is.Null);
                Assert.That(share.MountName, Is.Null);
            });
            Assert.That(await database.Nodes.AnyAsync(node => node.Id == _target.Id), Is.False);
            Assert.That((await ReadChildrenAsync(_shared.Id)).Node.Id, Is.EqualTo(_shared.Id));
        }

        private async Task GrantAgainAsync(NodeUserSharePermission permission)
        {
            await SignInAsync(Owner);
            await GrantAsync(_shared.Id, Recipient, permission);
            await SignInAsync(Recipient);
        }

        private async Task<ReceivedNodeShareDto> MountAsync(Guid parentId, string? name = null)
        {
            using HttpResponseMessage response = await SendMountAsync(_shared.Id, parentId, name);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ReceivedNodeShareDto>())!;
        }

        private Task<HttpResponseMessage> SendMountAsync(Guid nodeId, Guid parentId, string? name)
            => _client!.PutAsJsonAsync(
                $"/api/v1/layouts/nodes/{nodeId}/mount",
                new MountSharedNodeRequestDto(parentId, name));

        private Task<HttpResponseMessage> UnmountAsync()
            => _client!.DeleteAsync($"/api/v1/layouts/nodes/{_shared.Id}/mount");

        private async Task<ReceivedNodeShareDto> ReadReceivedAsync()
            => (await _client!.GetFromJsonAsync<ReceivedNodeShareDto[]>("/api/v1/layouts/shared-with-me"))!.Single();
    }
}
