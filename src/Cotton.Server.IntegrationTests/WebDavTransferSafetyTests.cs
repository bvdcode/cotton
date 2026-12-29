// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public class WebDavTransferSafetyTests : WebDavTestBase
    {
        private const string Username = "member";
        private HttpClient _webDav = null!;
        private NodeFileManifestDto _file = null!;

        [SetUp]
        public async Task PrepareTreeAsync()
        {
            await CreateMemberAsync(Username);
            await SignInAsync(Username);
            NodeDto folder = await CreateFolderAsync((await GetRootAsync()).Id, "folder");
            NodeDto nested = await CreateFolderAsync(folder.Id, "nested");
            _file = await UploadTextFileAsync(folder, "file.txt", "file content", new() { ["custom"] = "value" });
            await UploadTextFileAsync(nested, "nested.txt", "nested content");
            _webDav = await CreateWebDavClientAsync(Username);
        }

        [TearDown]
        public void DisposeWebDav()
        {
            _webDav.Dispose();
        }

        [TestCase("COPY", "folder", "folder", HttpStatusCode.Forbidden)]
        [TestCase("COPY", "folder/file.txt", "folder/FILE.txt", HttpStatusCode.Forbidden)]
        [TestCase("COPY", "folder", "folder/copy", HttpStatusCode.Conflict)]
        [TestCase("COPY", "folder", "folder/nested/copy", HttpStatusCode.Conflict)]
        [TestCase("COPY", "folder/nested", "folder", HttpStatusCode.Conflict)]
        [TestCase("COPY", "folder/file.txt", "folder", HttpStatusCode.Conflict)]
        [TestCase("MOVE", "folder", "folder/nested/moved", HttpStatusCode.Conflict)]
        [TestCase("MOVE", "folder/nested", "folder", HttpStatusCode.Conflict)]
        [TestCase("MOVE", "folder/file.txt", "folder", HttpStatusCode.Conflict)]
        public async Task OverlappingTransfer_IsRejectedWithoutChanges(
            string method,
            string source,
            string destination,
            HttpStatusCode expected)
        {
            IReadOnlyList<string> original = await CaptureAsync();

            using HttpResponseMessage response = await SendWebDavAsync(_webDav, method, source, destination: destination);

            Assert.That(response.StatusCode, Is.EqualTo(expected));
            Assert.That(await CaptureAsync(), Is.EqualTo(original));
        }

        [Test]
        public async Task Copy_PreservesFileMetadata()
        {
            using HttpResponseMessage folderCopy = await SendWebDavAsync(_webDav, "COPY", "folder", destination: "folder-copy");
            using HttpResponseMessage fileCopy = await SendWebDavAsync(_webDav, "COPY", "folder/file.txt", destination: "file-copy.txt");
            folderCopy.EnsureSuccessStatusCode();
            fileCopy.EnsureSuccessStatusCode();

            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            List<NodeFile> copies = await database.NodeFiles.AsNoTracking()
                .Where(file => file.FileManifestId == _file.FileManifestId && file.Id != _file.Id)
                .ToListAsync();
            Assert.That(copies, Has.Count.EqualTo(2));
            Assert.That(copies.Select(file => file.Metadata!["custom"]), Is.All.EqualTo("value"));
        }

        [Test]
        public async Task Copy_ReplacesExistingFolder()
        {
            NodeDto target = await CreateFolderAsync((await GetRootAsync()).Id, "target");
            await UploadTextFileAsync(target, "old.txt", "old content");

            using HttpResponseMessage response = await SendWebDavAsync(_webDav, "COPY", "folder", destination: "target");
            using HttpResponseMessage replaced = await SendWebDavAsync(_webDav, "GET", "target/old.txt");
            string content = await ReadWebDavFileAsync(_webDav, "target/nested/nested.txt");

            Assert.Multiple(() =>
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
                Assert.That(replaced.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(content, Is.EqualTo("nested content"));
            });
        }

        private async Task<IReadOnlyList<string>> CaptureAsync()
        {
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            Guid ownerId = await database.Nodes.Where(node => node.Name == "nested").Select(node => node.OwnerId).SingleAsync();
            return await UserAccessData.CaptureAsync(database, ownerId);
        }
    }
}
