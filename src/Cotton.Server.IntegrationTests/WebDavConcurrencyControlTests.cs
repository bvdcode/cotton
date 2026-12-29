// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public class WebDavConcurrencyControlTests : WebDavTestBase
    {
        private const string Username = "member";
        private HttpClient _webDav = null!;

        [SetUp]
        public async Task PrepareFilesAsync()
        {
            await CreateMemberAsync(Username);
            await SignInAsync(Username);
            NodeDto root = await GetRootAsync();
            NodeDto folder = await CreateFolderAsync(root.Id, "folder");
            await UploadTextFileAsync(folder, "file.txt", "original");
            await UploadTextFileAsync(root, "other.txt", "other");
            _webDav = await CreateWebDavClientAsync(Username);
        }

        [TearDown]
        public void DisposeWebDav()
        {
            _webDav.Dispose();
        }

        [Test]
        public async Task RefreshedLock_KeepsItsToken()
        {
            string token = await LockAsync("folder/file.txt");

            using HttpResponseMessage refreshed = await SendWebDavAsync(_webDav, "LOCK", "folder/file.txt", headers: WithToken(token));
            using HttpResponseMessage saved = await SendWebDavAsync(_webDav, "PUT", "folder/file.txt", "saved", headers: WithToken(token));
            using HttpResponseMessage unknown = await SendWebDavAsync(
                _webDav, "LOCK", "folder/file.txt", headers: WithToken("<opaquelocktoken:unknown>"));

            Assert.Multiple(() =>
            {
                Assert.That(refreshed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(saved.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
                Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed));
            });
        }

        [TestCase("folder/file.txt")]
        [TestCase("folder")]
        [TestCase("folder/file.txt/child")]
        public async Task LockedResource_CannotBeLockedAgain(string path)
        {
            await LockAsync("folder/file.txt");

            using HttpResponseMessage response = await SendWebDavAsync(_webDav, "LOCK", path, LockBody);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Locked));
        }

        [TestCase("DELETE", "folder", null)]
        [TestCase("MOVE", "folder", "moved")]
        [TestCase("MOVE", "other.txt", "folder/file.txt")]
        [TestCase("COPY", "other.txt", "folder/file.txt")]
        public async Task LockedResource_IsProtectedFromIndirectChanges(string method, string path, string? destination)
        {
            string token = await LockAsync("folder/file.txt");

            using HttpResponseMessage rejected = await SendWebDavAsync(_webDav, method, path, destination: destination);
            string content = await ReadWebDavFileAsync(_webDav, "folder/file.txt");
            using HttpResponseMessage accepted = await SendWebDavAsync(
                _webDav, method, path, destination: destination, headers: WithToken(token));

            Assert.Multiple(() =>
            {
                Assert.That(rejected.StatusCode, Is.EqualTo(HttpStatusCode.Locked));
                Assert.That(content, Is.EqualTo("original"));
                Assert.That(accepted.IsSuccessStatusCode, Is.True);
            });
        }

        [Test]
        public async Task LockedSource_CanBeCopied()
        {
            await LockAsync("folder/file.txt");

            using HttpResponseMessage response = await SendWebDavAsync(_webDav, "COPY", "folder/file.txt", destination: "copy.txt");

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }

        [Test]
        public async Task DeletedResource_ReleasesItsLock()
        {
            string token = await LockAsync("folder/file.txt");
            using HttpResponseMessage deleted = await SendWebDavAsync(_webDav, "DELETE", "folder/file.txt", headers: WithToken(token));

            using HttpResponseMessage created = await SendWebDavAsync(_webDav, "PUT", "folder/file.txt", "new");

            Assert.Multiple(() =>
            {
                Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
                Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            });
        }

        [TestCase("PUT", "If-None-Match", "*")]
        [TestCase("PUT", "If-Match", "\"sha256-stale\"")]
        [TestCase("DELETE", "If-Match", "\"sha256-stale\"")]
        public async Task FailedPrecondition_KeepsExistingFile(string method, string header, string value)
        {
            using HttpResponseMessage response = await SendWebDavAsync(
                _webDav, method, "folder/file.txt", method == "PUT" ? "changed" : null, headers: new() { [header] = value });

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed));
            Assert.That(await ReadWebDavFileAsync(_webDav, "folder/file.txt"), Is.EqualTo("original"));
        }

        [Test]
        public async Task SatisfiedPrecondition_AllowsWrite()
        {
            using HttpResponseMessage current = await SendWebDavAsync(_webDav, "GET", "folder/file.txt");
            string entityTag = current.Headers.ETag!.ToString();

            using HttpResponseMessage updated = await SendWebDavAsync(
                _webDav, "PUT", "folder/file.txt", "changed", headers: new() { ["If-Match"] = entityTag });
            using HttpResponseMessage created = await SendWebDavAsync(
                _webDav, "PUT", "folder/new.txt", "new", headers: new() { ["If-None-Match"] = "*" });
            using HttpResponseMessage missing = await SendWebDavAsync(
                _webDav, "PUT", "folder/missing.txt", "new", headers: new() { ["If-Match"] = entityTag });

            Assert.Multiple(() =>
            {
                Assert.That(updated.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
                Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
                Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed));
            });
        }

        private async Task<string> LockAsync(string path)
        {
            using HttpResponseMessage response = await SendWebDavAsync(_webDav, "LOCK", path, LockBody);
            response.EnsureSuccessStatusCode();
            return response.Headers.GetValues("Lock-Token").Single();
        }

        private static Dictionary<string, string> WithToken(string token) => new() { ["If"] = $"({token})" };
    }
}
