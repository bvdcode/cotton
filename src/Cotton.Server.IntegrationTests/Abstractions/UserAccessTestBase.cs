// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Models.Requests;
using Cotton.Routines;
using Cotton.Server.IntegrationTests.Helpers;
using System.Net.Http.Headers;
using System.IdentityModel.Tokens.Jwt;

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

        private protected void SetBearerToken(string token)
        {
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        private protected static Task<HttpResponseMessage> RunWithoutExecutionContextAsync(Func<Task<HttpResponseMessage>> action)
        {
            using (ExecutionContext.SuppressFlow())
            {
                return Task.Run(action);
            }
        }

        private protected async Task GrantAsync(
            Guid nodeId,
            string username,
            NodeUserSharePermission permission = NodeUserSharePermission.Viewer)
        {
            using HttpResponseMessage response = await _client!.PutAsJsonAsync(
                $"/api/v1/layouts/nodes/{nodeId}/shares",
                new GrantNodeUserShareRequestDto(username, permission));
            response.EnsureSuccessStatusCode();
        }

        private protected async Task<NodeContentDto> ReadChildrenAsync(Guid nodeId)
            => (await _client!.GetFromJsonAsync<NodeContentDto>($"/api/v1/layouts/nodes/{nodeId}/children"))!;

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

        private protected async Task AssertForeignAccessCasesAsync(
            PrivateUserData foreign,
            IReadOnlyList<ForeignAccessCase> cases)
            => await AssertForeignAccessCasesAsync(foreign, cases, item => item.Expected, _ => false);

        private protected async Task AssertForeignAccessCasesAsync(
            PrivateUserData foreign,
            IReadOnlyList<ForeignAccessCase> cases,
            Func<ForeignAccessCase, HttpStatusCode> expectedStatus,
            Func<ForeignAccessCase, bool> mayDisclose)
        {
            IReadOnlyList<string> original = await CaptureAsync(foreign.UserId);
            List<string> violations = [];
            foreach (ForeignAccessCase item in cases)
            {
                using HttpRequestMessage request = new(new HttpMethod(item.Endpoint.Method), item.Path);
                if (item.Body is not null)
                {
                    request.Content = JsonContent.Create(item.Body, item.Body.GetType());
                }

                using HttpResponseMessage response = await _client!.SendAsync(request);
                string body = await response.Content.ReadAsStringAsync();
                HttpStatusCode expected = expectedStatus(item);
                if (response.StatusCode != expected)
                {
                    violations.Add($"{item} returned {(int)response.StatusCode}, expected {(int)expected}.");
                }
                if (!mayDisclose(item) && body.Contains(foreign.Marker, StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add($"{item} disclosed private data.");
                }
                IReadOnlyList<string> current = await CaptureAsync(foreign.UserId);
                if (!current.SequenceEqual(original))
                {
                    violations.Add($"{item} changed private data.");
                    original = current;
                }
            }

            Assert.That(violations, Is.Empty);
        }

        private protected async Task<HttpResponseMessage> SendAsync(ForeignAccessCase item)
        {
            using HttpRequestMessage request = new(new HttpMethod(item.Endpoint.Method), item.Path);
            if (item.Body is not null)
            {
                request.Content = JsonContent.Create(item.Body, item.Body.GetType());
            }
            return await _client!.SendAsync(request);
        }

        private async Task<IReadOnlyList<string>> CaptureAsync(Guid userId)
        {
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            return await UserAccessData.CaptureAsync(database, userId);
        }

        private protected async Task ConfirmRecentFactorAsync()
        {
            JwtSecurityToken token = new JwtSecurityTokenHandler().ReadJwtToken(
                _client!.DefaultRequestHeaders.Authorization!.Parameter);
            Guid userId = Guid.Parse(token.Subject);
            string sessionId = token.Claims.Single(claim => claim.Type == JwtRegisteredClaimNames.Sid).Value;
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<RecentFactorProof>().Prepare(userId, sessionId)();
        }
    }
}
