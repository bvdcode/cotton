// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models.Enums;
using Cotton.Files;
using Cotton.Server.Hubs;
using Cotton.Server.IntegrationTests.Abstractions;
using Cotton.Server.IntegrationTests.Helpers;
using Cotton.Server.Models.Dto;
using Cotton.Server.Models.Requests;
using Microsoft.AspNetCore.SignalR;

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public class SharedFolderEventsTests : UserAccessTestBase
    {
        private const string Owner = "events-owner";
        private const string Editor = "events-editor";
        private const string Viewer = "events-viewer";
        private const string FolderContentsChanged = "FolderContentsChanged";

        private readonly RecordingHubContext _hub = new();
        private Guid _ownerId;
        private Guid _editorId;
        private Guid _viewerId;
        private NodeDto _root = null!;
        private NodeDto _shared = null!;

        protected override void ConfigureTestServices(IServiceCollection services)
            => services.AddSingleton<IHubContext<EventHub>>(_hub);

        [SetUp]
        public async Task ShareFolderAsync()
        {
            _ownerId = await CreateMemberAsync(Owner);
            _editorId = await CreateMemberAsync(Editor);
            _viewerId = await CreateMemberAsync(Viewer);
            await CreateMemberAsync("events-stranger");
            await SignInAsync(Owner);
            _root = await GetRootAsync();
            _shared = await CreateFolderAsync(_root.Id, "shared");
            await GrantAsync(_shared.Id, Editor, NodeUserSharePermission.Editor);
            await GrantAsync(_shared.Id, Viewer);
        }

        [Test]
        public async Task EditorChangesReachOwnerAndEveryParticipant()
        {
            NodeFileManifestDto file = await UploadTextFileAsync(_shared, "file.txt", "file");
            await SignInAsync(Editor);

            _hub.Clear();
            NodeDto folder = await CreateFolderAsync(_shared.Id, "folder");
            AssertEvents("NodeCreated", folder.Id, _shared.Id);

            _hub.Clear();
            (await _client!.PatchAsJsonAsync($"/api/v1/files/{file.Id}/move", new MoveFileRequestDto { ParentId = folder.Id }))
                .EnsureSuccessStatusCode();
            AssertEvents("FileMoved", _shared.Id, folder.Id);

            _hub.Clear();
            (await _client.DeleteAsync($"/api/v1/files/{file.Id}")).EnsureSuccessStatusCode();
            AssertEvents("FileDeleted", folder.Id);

            _hub.Clear();
            (await _client.DeleteAsync($"/api/v1/layouts/nodes/{folder.Id}")).EnsureSuccessStatusCode();
            AssertEvents("NodeDeleted", _shared.Id);
        }

        [Test]
        public async Task BatchDeletionByEditorReachesOwnerAndParticipants()
        {
            NodeFileManifestDto file = await UploadTextFileAsync(_shared, "file.txt", "file");
            await SignInAsync(Editor);
            _hub.Clear();

            (await _client!.PostAsJsonAsync("/api/v1/items/delete", new BatchItemsRequestDto
            {
                Items = [new BatchItemRequestDto { Id = file.Id, Kind = BatchItemKind.File }],
            })).EnsureSuccessStatusCode();

            AssertEvents(FolderContentsChanged, _shared.Id);
        }

        [Test]
        public async Task ParticipantsNeverLearnAboutPrivateFolders()
        {
            NodeDto secret = await CreateFolderAsync(_root.Id, "secret");
            NodeFileManifestDto file = await UploadTextFileAsync(_shared, "file.txt", "file");
            _hub.Clear();

            await CreateFolderAsync(secret.Id, "hidden");
            Assert.That(_hub.Events.Select(item => item.UserId).Distinct(), Is.EqualTo(new[] { _ownerId }));

            _hub.Clear();
            (await _client!.PatchAsJsonAsync($"/api/v1/files/{file.Id}/move", new MoveFileRequestDto { ParentId = secret.Id }))
                .EnsureSuccessStatusCode();
            AssertEvents("FileMoved", _shared.Id);

            _hub.Clear();
            (await _client.PatchAsJsonAsync(
                $"/api/v1/layouts/nodes/{_shared.Id}/rename", new RenameNodeRequestDto { Name = "renamed" }))
                .EnsureSuccessStatusCode();
            AssertEvents("NodeRenamed", _shared.Id);
        }

        [Test]
        public async Task RevokedParticipantReceivesNoEvents()
        {
            (await _client!.DeleteAsync($"/api/v1/layouts/nodes/{_shared.Id}/shares/{_viewerId}")).EnsureSuccessStatusCode();
            _hub.Clear();

            await CreateFolderAsync(_shared.Id, "after");

            Assert.That(_hub.Events.Select(item => item.UserId).Distinct(), Is.EquivalentTo(new[] { _ownerId, _editorId }));
        }

        [Test]
        public async Task MountChangesReachOnlyTheRecipient()
        {
            await SignInAsync(Viewer);
            NodeDto root = await GetRootAsync();
            NodeDto target = await CreateFolderAsync(root.Id, "target");
            string path = $"/api/v1/layouts/nodes/{_shared.Id}/mount";

            _hub.Clear();
            (await _client!.PutAsJsonAsync(path, new MountSharedNodeRequestDto(root.Id, Name: null)))
                .EnsureSuccessStatusCode();
            AssertMountEvent(root.Id);

            _hub.Clear();
            (await _client.PutAsJsonAsync(path, new MountSharedNodeRequestDto(target.Id, Name: null)))
                .EnsureSuccessStatusCode();
            AssertMountEvent(root.Id, target.Id);

            _hub.Clear();
            (await _client.DeleteAsync(path)).EnsureSuccessStatusCode();
            AssertMountEvent(target.Id);

            (await _client.PutAsJsonAsync(path, new MountSharedNodeRequestDto(target.Id, Name: null)))
                .EnsureSuccessStatusCode();
            await SignInAsync(Owner);
            _hub.Clear();
            (await _client.DeleteAsync($"/api/v1/layouts/nodes/{_shared.Id}/shares/{_viewerId}")).EnsureSuccessStatusCode();
            AssertMountEvent(target.Id);
        }

        [Test]
        public async Task DeletingAndRestoringReachesEveryFolderHoldingTheMount([Values] bool batch)
        {
            NodeDto box = await CreateFolderAsync(_root.Id, "box");
            NodeDto inner = await CreateFolderAsync(box.Id, "inner");
            await GrantAsync(inner.Id, Editor);
            await GrantAsync(inner.Id, Viewer);
            string path = $"/api/v1/layouts/nodes/{box.Id}";
            Guid[] roots = [await GetRootIdAsync(Editor), await GetRootIdAsync(Viewer)];
            await SignInAsync(Owner);

            _hub.Clear();
            await DeleteFolderAsync(path, box.Id, batch, skipTrash: false);
            AssertRecipientsNotified(roots);

            _hub.Clear();
            (await _client!.PostAsync($"{path}/restore", null)).EnsureSuccessStatusCode();
            AssertRecipientsNotified(roots);

            await ConfirmRecentFactorAsync();
            _hub.Clear();
            await DeleteFolderAsync(path, box.Id, batch, skipTrash: true);
            AssertRecipientsNotified(roots);
        }

        private async Task<Guid> GetRootIdAsync(string username)
        {
            await SignInAsync(username);
            return (await GetRootAsync()).Id;
        }

        private async Task DeleteFolderAsync(string path, Guid folderId, bool batch, bool skipTrash)
        {
            using HttpResponseMessage response = batch
                ? await _client!.PostAsJsonAsync("/api/v1/items/delete", new BatchItemsRequestDto
                {
                    Items = [new BatchItemRequestDto { Id = folderId, Kind = BatchItemKind.Folder }],
                    SkipTrash = skipTrash,
                })
                : await _client!.DeleteAsync($"{path}?skipTrash={skipTrash}");
            response.EnsureSuccessStatusCode();
        }

        private void AssertRecipientsNotified(Guid[] rootIds)
        {
            Guid[] notified = [.. _hub.Events
                .Where(item => item.Method == FolderContentsChanged)
                .SelectMany(item => ((FolderContentsChangedEventDto)item.Payload!).NodeIds)];
            Assert.That(notified.Intersect(rootIds), Is.EquivalentTo(rootIds));
        }

        private void AssertMountEvent(params Guid[] folderIds)
        {
            HubEvent item = _hub.Events.Single();
            Assert.Multiple(() =>
            {
                Assert.That(item.UserId, Is.EqualTo(_viewerId));
                Assert.That(item.Method, Is.EqualTo(FolderContentsChanged));
                Assert.That(((FolderContentsChangedEventDto)item.Payload!).NodeIds, Is.EqualTo(folderIds));
            });
        }

        private void AssertEvents(string ownerMethod, params Guid[] visibleFolderIds)
        {
            IReadOnlyList<HubEvent> events = _hub.Events;
            Assert.That(events.Count(item => item.UserId == _ownerId && item.Method == ownerMethod), Is.EqualTo(1));
            List<HubEvent> received = [.. events.Where(item => item.UserId != _ownerId)];
            Assert.That(received.Select(item => item.UserId), Is.EquivalentTo(new[] { _editorId, _viewerId }));
            foreach (HubEvent item in received)
            {
                Assert.That(item.Method, Is.EqualTo(FolderContentsChanged));
                Assert.That(((FolderContentsChangedEventDto)item.Payload!).NodeIds, Is.EquivalentTo(visibleFolderIds));
            }
        }
    }
}
