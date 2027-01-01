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
