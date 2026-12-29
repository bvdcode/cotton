// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Routines;
using System.Net.Http.Headers;

namespace Cotton.Server.IntegrationTests.Abstractions
{
    public abstract class UserAccessTestBase : FileEndpointTestBase
    {
        private protected const string MemberPassword = "UserPass_123";
        private protected const string AdministratorUsername = "testuser";
        private protected const string AdministratorPassword = "testpassword";

        private protected async Task<Guid> CreateMemberAsync(string username)
        {
            await SignInAsync(AdministratorUsername, AdministratorPassword);
            using HttpResponseMessage response = await _client!.PostAsJsonAsync("/api/v1/users", new
            {
                Username = username,
                Email = $"{username}@example.test",
                Password = MemberPassword,
                Role = UserRole.User,
            });
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<Cotton.Auth.UserDto>())!.Id;
        }

        private protected async Task SignInAsync(string username, string password = MemberPassword)
        {
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                await LoginAsync(username, password));
        }

        private protected async Task<NodeDto> GetRootAsync()
            => (await _client!.GetFromJsonAsync<NodeDto>("/api/v1/layouts/resolver"))!;

        private protected async Task<PrivateUserData> CreatePrivateDataAsync(Guid userId)
        {
            string marker = $"private-{Guid.NewGuid():N}";
            NodeDto root = await GetRootAsync();
            NodeDto folder = await CreateFolderAsync(root.Id, $"{marker}-folder");
            NodeDto nested = await CreateFolderAsync(folder.Id, $"{marker}-nested");
            NodeFileManifestDto file = await UploadTextFileAsync(folder, $"{marker}.txt", $"{marker} first");
            file = await UpdateTextFileAsync(file, folder, $"{marker} second");
            Guid versionId = (await GetVersionsAsync(file.Id)).Single(version => !version.IsCurrent).Id;
            string chunkHash = await UploadChunkAndGetHashAsync($"{marker} second");

            NodeDto trashedFolder = await CreateFolderAsync(root.Id, $"{marker}-trashed");
            NodeFileManifestDto trashedFile = await UploadTextFileAsync(root, $"{marker}-trashed.txt", $"{marker} trashed");
            (await _client!.DeleteAsync($"/api/v1/layouts/nodes/{trashedFolder.Id}")).EnsureSuccessStatusCode();
            (await _client.DeleteAsync($"/api/v1/files/{trashedFile.Id}")).EnsureSuccessStatusCode();

            await _client.GetStringAsync($"/api/v1/files/{file.Id}/download-link");
            await _client.GetStringAsync($"/api/v1/layouts/nodes/{folder.Id}/share-link");

            using HttpResponseMessage routineResponse = await _client.PostAsJsonAsync(
                "/api/v1/routines",
                UserAccessData.CreateRoutineDraft(folder.Id, marker));
            routineResponse.EnsureSuccessStatusCode();
            RoutineDto routine = (await routineResponse.Content.ReadFromJsonAsync<RoutineDto>())!;

            (await _client.PostAsync("/api/v1/notifications/test", null)).EnsureSuccessStatusCode();
            List<SessionDto> sessions = (await _client.GetFromJsonAsync<List<SessionDto>>("/api/v1/auth/sessions"))!;

            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            Guid notificationId = await database.Notifications
                .Where(notification => notification.UserId == userId)
                .Select(notification => notification.Id)
                .FirstAsync();
            Guid fileLinkId = await database.DownloadTokens
                .Where(link => link.NodeFileId == file.Id)
                .Select(link => link.Id)
                .SingleAsync();
            Guid folderLinkId = await database.NodeShareTokens
                .Where(link => link.NodeId == folder.Id)
                .Select(link => link.Id)
                .SingleAsync();
            UserPasskeyCredential passkey = UserAccessData.CreatePasskey(userId, marker);
            UserExternalIdentity identity = UserAccessData.CreateExternalIdentity(userId, marker);
            database.UserPasskeyCredentials.Add(passkey);
            database.UserExternalIdentities.Add(identity);
            await database.SaveChangesAsync();

            return new PrivateUserData(
                userId,
                marker,
                root,
                folder,
                nested,
                file,
                versionId,
                chunkHash,
                trashedFolder,
                trashedFile,
                fileLinkId,
                folderLinkId,
                routine,
                notificationId,
                passkey.Id,
                identity.Id,
                sessions.Single().SessionId);
        }
    }
}
