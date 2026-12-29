// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using System.IdentityModel.Tokens.Jwt;

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public class UserIsolationTests : UserAccessTestBase
    {
        private const string OwnerUsername = "owner";
        private const string MemberUsername = "member";

        [TestCase(MemberUsername, MemberPassword)]
        [TestCase(AdministratorUsername, AdministratorPassword)]
        public async Task ForeignResources_AreNeitherDisclosedNorChanged(string username, string password)
        {
            PrivateUserData foreign = await CreateOwnerDataAsync();
            await CreateMemberAsync(MemberUsername);
            await SignInAsync(username, password);
            IReadOnlyList<ForeignAccessCase> cases = await CreateCasesAsync(foreign);
            await ConfirmRecentFactorAsync();
            IReadOnlyList<string> original = await CaptureAsync(foreign.UserId);

            List<string> violations = [];
            foreach (ForeignAccessCase item in cases)
            {
                using HttpResponseMessage response = await SendAsync(item);
                string body = await response.Content.ReadAsStringAsync();
                if (response.StatusCode != item.Expected)
                {
                    violations.Add($"{item} returned {(int)response.StatusCode}, expected {(int)item.Expected}.");
                }
                if (body.Contains(foreign.Marker, StringComparison.OrdinalIgnoreCase))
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

        [Test]
        public async Task ForeignAccessCases_AddressExistingEndpointsAndResources()
        {
            PrivateUserData own = await CreateOwnerDataAsync();
            IReadOnlyList<ForeignAccessCase> cases = await CreateCasesAsync(own);

            Assert.That(cases.Select(item => item.Endpoint).ToHashSet(), Is.EquivalentTo(EndpointAccessCatalog.UserResources));
            Assert.That(cases.Where(item => !MatchesRoute(item)), Is.Empty);
            List<ForeignAccessCase> unreachable = [];
            foreach (ForeignAccessCase item in cases.Where(item => item.Endpoint.Method == HttpMethod.Get.Method))
            {
                using HttpResponseMessage response = await SendAsync(item);
                if (!response.IsSuccessStatusCode)
                {
                    unreachable.Add(item);
                }
            }

            Assert.That(unreachable.Select(item => item.Path), Is.EqualTo(new[] { $"/api/v1/files/{own.TrashedFile.Id}/content" }));
        }

        [TestCase(MemberUsername, MemberPassword)]
        [TestCase(AdministratorUsername, AdministratorPassword)]
        public async Task AccountListings_ContainOnlyOwnData(string username, string password)
        {
            PrivateUserData foreign = await CreateOwnerDataAsync();
            string[] identifiers =
            [
                foreign.UserId.ToString(),
                foreign.Marker,
                foreign.Root.Id.ToString(),
                foreign.Folder.Id.ToString(),
                foreign.File.Id.ToString(),
                foreign.FileLinkId.ToString(),
                foreign.FolderLinkId.ToString(),
                foreign.Routine.Id.ToString(),
                foreign.NotificationId.ToString(),
                foreign.PasskeyId.ToString(),
                foreign.IdentityId.ToString(),
                foreign.SessionId,
            ];
            string ownerListings = await ReadAccountListingsAsync();
            Assert.That(identifiers.Where(identifier => !ownerListings.Contains(identifier)), Is.Empty);

            await CreateMemberAsync(MemberUsername);
            await SignInAsync(username, password);
            string listings = await ReadAccountListingsAsync();

            Assert.That(identifiers.Where(listings.Contains), Is.Empty);
        }

        [Test]
        public async Task CreatedFile_StartsItsOwnVersionHistory()
        {
            PrivateUserData foreign = await CreateOwnerDataAsync();
            await CreateMemberAsync(MemberUsername);
            await SignInAsync(MemberUsername);
            NodeDto root = await GetRootAsync();
            string chunkHash = await UploadChunkAndGetHashAsync("own content");

            using HttpResponseMessage response = await _client!.PostAsJsonAsync("/api/v1/files/from-chunks", new CreateFileFromChunksRequestDto
            {
                NodeId = root.Id,
                Name = "own.txt",
                ContentType = "text/plain",
                ChunkHashes = [chunkHash],
                Hash = chunkHash,
                OriginalNodeFileId = foreign.File.Id,
            });

            response.EnsureSuccessStatusCode();
            NodeFileManifestDto created = (await response.Content.ReadFromJsonAsync<NodeFileManifestDto>())!;
            NodeContentDto content = (await _client.GetFromJsonAsync<NodeContentDto>($"/api/v1/layouts/nodes/{root.Id}/children"))!;
            Assert.Multiple(() =>
            {
                Assert.That(created.OriginalNodeFileId, Is.EqualTo(created.Id));
                Assert.That(content.Files.Select(file => file.Id), Is.EqualTo(new[] { created.Id }));
            });
        }

        private async Task<PrivateUserData> CreateOwnerDataAsync()
        {
            Guid ownerId = await CreateMemberAsync(OwnerUsername);
            await SignInAsync(OwnerUsername);
            return await CreatePrivateDataAsync(ownerId);
        }

        private async Task<IReadOnlyList<ForeignAccessCase>> CreateCasesAsync(PrivateUserData foreign)
        {
            NodeDto root = await GetRootAsync();
            NodeDto folder = await CreateFolderAsync(root.Id, "own");
            NodeFileManifestDto file = await UploadTextFileAsync(folder, "own.txt", "own");
            string chunkHash = await UploadChunkAndGetHashAsync("own content");
            return ForeignAccessCases.Create(foreign, folder, file, chunkHash);
        }

        private async Task<HttpResponseMessage> SendAsync(ForeignAccessCase item)
        {
            using HttpRequestMessage request = new(new HttpMethod(item.Endpoint.Method), item.Path);
            if (item.Body is not null)
            {
                request.Content = JsonContent.Create(item.Body, item.Body.GetType());
            }
            return await _client!.SendAsync(request);
        }

        private async Task ConfirmRecentFactorAsync()
        {
            JwtSecurityToken token = new JwtSecurityTokenHandler().ReadJwtToken(
                _client!.DefaultRequestHeaders.Authorization!.Parameter);
            Guid userId = Guid.Parse(token.Subject);
            string sessionId = token.Claims.Single(claim => claim.Type == JwtRegisteredClaimNames.Sid).Value;
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<RecentFactorProof>().Prepare(userId, sessionId)();
        }

        private async Task<string> ReadAccountListingsAsync()
        {
            StringBuilder listings = new();
            foreach (EndpointKey endpoint in EndpointAccessCatalog.SignedIn
                .Where(endpoint => endpoint.Method == HttpMethod.Get.Method && !endpoint.Route.Contains('{')))
            {
                using HttpResponseMessage response = await _client!.GetAsync($"/{endpoint.Route}");
                Assert.That(response.IsSuccessStatusCode, Is.True, endpoint.ToString());
                listings.AppendLine(await response.Content.ReadAsStringAsync());
            }
            return listings.ToString();
        }

        private async Task<IReadOnlyList<string>> CaptureAsync(Guid userId)
        {
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            CottonDbContext database = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
            return await UserAccessData.CaptureAsync(database, userId);
        }

        private static bool MatchesRoute(ForeignAccessCase item)
            => new TemplateMatcher(TemplateParser.Parse(item.Endpoint.Route), new RouteValueDictionary())
                .TryMatch(new PathString(item.Path.Split('?')[0]), new RouteValueDictionary());
    }
}
