// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public class QueuedMutationTests : UserAccessTestBase
    {
        private static readonly TimeSpan _queueObservationTime = TimeSpan.FromSeconds(1);
        private NodeDto _root = null!;

        [SetUp]
        public async Task SignInMemberAsync()
        {
            await CreateMemberAsync("member");
            await SignInAsync("member");
            _root = await GetRootAsync();
        }

        [Test]
        public async Task RestoreVersion_KeepsContentSavedWhileWaiting()
        {
            NodeFileManifestDto file = await UploadTextFileAsync(_root, "file.txt", "first");
            await UpdateTextFileAsync(file, _root, "second");
            NodeFileManifestDto latest = await UploadTextFileAsync(_root, "latest.txt", "latest");
            Guid versionId = (await GetVersionsAsync(file.Id)).Single(version => !version.IsCurrent).Id;

            using HttpResponseMessage response = await RunQueuedAsync(
                () => _client!.PostAsync($"/api/v1/files/{file.Id}/versions/{versionId}/restore", null),
                async database => (await database.NodeFiles.SingleAsync(row => row.Id == file.Id)).FileManifestId = latest.FileManifestId);

            response.EnsureSuccessStatusCode();
            List<Cotton.Files.FileVersionDto> versions = await GetVersionsAsync(file.Id);
            Assert.Multiple(() =>
            {
                Assert.That(versions.Single(version => version.IsCurrent).FileManifestId, Is.EqualTo(file.FileManifestId));
                Assert.That(
                    versions.Where(version => !version.IsCurrent).Select(version => version.FileManifestId),
                    Does.Contain(latest.FileManifestId));
            });
        }

        [Test]
        public async Task DeleteFile_RechecksExpectedContentAfterWaiting()
        {
            NodeFileManifestDto file = await UploadTextFileAsync(_root, "file.txt", "first");
            NodeFileManifestDto latest = await UploadTextFileAsync(_root, "latest.txt", "latest");

            using HttpResponseMessage response = await RunQueuedAsync(
                () => DeleteFileAsync(file),
                async database => (await database.NodeFiles.SingleAsync(row => row.Id == file.Id)).FileManifestId = latest.FileManifestId);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed));
            Assert.That(await _client!.GetStringAsync($"/api/v1/files/{file.Id}/content"), Is.EqualTo("latest"));
        }

        [Test]
        public async Task PermanentFolderDeletion_KeepsFoldersMovedOutWhileWaiting()
        {
            NodeDto folder = await CreateFolderAsync(_root.Id, "folder");
            NodeDto moved = await CreateFolderAsync(folder.Id, "moved");
            NodeFileManifestDto file = await UploadTextFileAsync(moved, "file.txt", "kept");

            using HttpResponseMessage response = await RunQueuedAsync(
                () => _client!.DeleteAsync($"/api/v1/layouts/nodes/{folder.Id}?skipTrash=true"),
                async database => (await database.Nodes.SingleAsync(row => row.Id == moved.Id)).ParentId = _root.Id);

            response.EnsureSuccessStatusCode();
            Assert.That(await _client!.GetStringAsync($"/api/v1/files/{file.Id}/content"), Is.EqualTo("kept"));
        }

        private async Task<HttpResponseMessage> RunQueuedAsync(
            Func<Task<HttpResponseMessage>> sendAsync,
            Func<CottonDbContext, Task> changeAsync)
        {
            ILayoutMutationGate gate = _factory!.Services.GetRequiredService<ILayoutMutationGate>();
            Task<HttpResponseMessage> response;
            await using (IAsyncDisposable lease = await gate.EnterAsync(_root.LayoutId, CancellationToken.None))
            {
                using (ExecutionContext.SuppressFlow())
                {
                    response = Task.Run(sendAsync);
                }
                await Task.Delay(_queueObservationTime);
                Assert.That(response.IsCompleted, Is.False);

                await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
                CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
                await changeAsync(database);
                await database.SaveChangesAsync();
            }

            return await response;
        }

        private async Task<HttpResponseMessage> DeleteFileAsync(NodeFileManifestDto file)
        {
            using HttpRequestMessage request = new(HttpMethod.Delete, $"/api/v1/files/{file.Id}");
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{file.ETag}\"");
            return await _client!.SendAsync(request);
        }
    }
}
