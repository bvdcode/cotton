// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public class WebDavIsolationTests : WebDavTestBase
    {
        private const string OwnerUsername = "owner";
        private const string MemberUsername = "member";

        [Test]
        public async Task Stranger_CannotReachOwnerPaths()
        {
            Guid ownerId = await CreateMemberAsync(OwnerUsername);
            await SignInAsync(OwnerUsername);
            PrivateUserData owner = await CreatePrivateDataAsync(ownerId);
            string ownerToken = await _client!.GetStringAsync("/api/v1/auth/webdav/token");
            using HttpClient ownerWebDav = CreateWebDavClient(OwnerUsername, ownerToken);
            await CreateMemberAsync(MemberUsername);
            await SignInAsync(MemberUsername);
            using HttpClient memberWebDav = await CreateWebDavClientAsync(MemberUsername);
            using HttpClient mismatched = CreateWebDavClient(MemberUsername, ownerToken);
            string filePath = $"{owner.Folder.Name}/{owner.File.Name}";
            IReadOnlyList<string> original = await CaptureAsync(ownerId);

            using HttpResponseMessage listing = await SendWebDavAsync(memberWebDav, "PROPFIND", string.Empty);
            string listingBody = await listing.Content.ReadAsStringAsync();
            using HttpResponseMessage read = await SendWebDavAsync(memberWebDav, "GET", filePath);
            using HttpResponseMessage written = await SendWebDavAsync(memberWebDav, "PUT", filePath, "planted");
            using HttpResponseMessage moved = await SendWebDavAsync(memberWebDav, "MOVE", filePath, destination: "stolen.txt");
            using HttpResponseMessage copied = await SendWebDavAsync(memberWebDav, "COPY", filePath, destination: "stolen.txt");
            using HttpResponseMessage deleted = await SendWebDavAsync(memberWebDav, "DELETE", owner.Folder.Name);
            using HttpResponseMessage impersonated = await SendWebDavAsync(mismatched, "PROPFIND", string.Empty);

            Assert.Multiple(() =>
            {
                Assert.That(listing.IsSuccessStatusCode, Is.True);
                Assert.That(listingBody, Does.Not.Contain(owner.Marker));
                Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(written.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
                Assert.That(moved.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(copied.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(impersonated.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            });
            Assert.That(await CaptureAsync(ownerId), Is.EqualTo(original));
            Assert.That(await ReadWebDavFileAsync(ownerWebDav, filePath), Does.Contain(owner.Marker));
        }

        [Test]
        public async Task Lock_DoesNotAffectSamePathOfAnotherUser()
        {
            await CreateMemberAsync(OwnerUsername);
            await SignInAsync(OwnerUsername);
            using HttpClient ownerWebDav = await CreateWebDavClientAsync(OwnerUsername);
            await CreateMemberAsync(MemberUsername);
            await SignInAsync(MemberUsername);
            using HttpClient memberWebDav = await CreateWebDavClientAsync(MemberUsername);
            using HttpResponseMessage locked = await SendWebDavAsync(ownerWebDav, "LOCK", "shared-name.txt", LockBody);

            using HttpResponseMessage response = await SendWebDavAsync(memberWebDav, "PUT", "shared-name.txt", "content");

            Assert.Multiple(() =>
            {
                Assert.That(locked.IsSuccessStatusCode, Is.True);
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            });
        }

        private async Task<IReadOnlyList<string>> CaptureAsync(Guid userId)
        {
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            return await UserAccessData.CaptureAsync(scope.ServiceProvider.GetRequiredService<CottonDbContext>(), userId);
        }
    }
}
