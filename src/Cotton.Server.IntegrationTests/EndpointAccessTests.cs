// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Microsoft.AspNetCore.Routing;
using System.Text.RegularExpressions;

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public partial class EndpointAccessTests : UserAccessTestBase
    {
        private const string DatabaseBackupRoute = "api/v1/server/database-backup";
        private const string WebDavRoute = "api/v1/webdav";

        [Test]
        public void Endpoints_RequireReviewedAccessLevels()
        {
            IReadOnlyDictionary<EndpointKey, EndpointAccessLevel> endpoints = ReadEndpoints();

            Assert.Multiple(() =>
            {
                Assert.That(GetKeys(endpoints, EndpointAccessLevel.Public), Is.EquivalentTo(EndpointAccessCatalog.Public));
                Assert.That(
                    GetKeys(endpoints, EndpointAccessLevel.SignedIn),
                    Is.EquivalentTo(EndpointAccessCatalog.SignedIn.Concat(EndpointAccessCatalog.UserResources)));
                Assert.That(
                    GetKeys(endpoints, EndpointAccessLevel.Credential).Where(key => key.Route != DatabaseBackupRoute),
                    Has.All.Matches<EndpointKey>(key => key.Route.StartsWith(WebDavRoute, StringComparison.Ordinal)));
            });
        }

        [Test]
        public async Task ProtectedEndpoints_RejectGuests()
        {
            IEnumerable<EndpointKey> endpoints = ReadEndpoints()
                .Where(endpoint => endpoint.Value != EndpointAccessLevel.Public)
                .Select(endpoint => endpoint.Key);

            await AssertStatusAsync(endpoints, HttpStatusCode.Unauthorized);
        }

        [Test]
        public async Task AdministrationEndpoints_RejectMembers()
        {
            await CreateMemberAsync("member");
            await SignInAsync("member");

            await AssertStatusAsync(GetKeys(ReadEndpoints(), EndpointAccessLevel.Administrator), HttpStatusCode.Forbidden);
        }

        private async Task AssertStatusAsync(IEnumerable<EndpointKey> endpoints, HttpStatusCode expected)
        {
            Dictionary<EndpointKey, HttpStatusCode> unexpected = [];
            int checkedCount = 0;
            foreach (EndpointKey endpoint in endpoints)
            {
                string method = endpoint.Method == "*" ? HttpMethod.Post.Method : endpoint.Method;
                using HttpRequestMessage request = new(new HttpMethod(method), $"/{FillRoute(endpoint.Route)}");
                using HttpResponseMessage response = await _client!.SendAsync(request);
                if (response.StatusCode != expected)
                {
                    unexpected.Add(endpoint, response.StatusCode);
                }
                checkedCount++;
            }

            Assert.That(checkedCount, Is.GreaterThan(0));
            Assert.That(unexpected, Is.Empty);
        }

        private IReadOnlyDictionary<EndpointKey, EndpointAccessLevel> ReadEndpoints()
            => EndpointAccessReader.Read(_factory!.Services.GetRequiredService<EndpointDataSource>());

        private static IEnumerable<EndpointKey> GetKeys(
            IReadOnlyDictionary<EndpointKey, EndpointAccessLevel> endpoints,
            EndpointAccessLevel level)
            => endpoints.Where(endpoint => endpoint.Value == level).Select(endpoint => endpoint.Key);

        private static string FillRoute(string route)
            => RouteParameter().Replace(route, parameter => parameter.Groups["constraint"].Value switch
            {
                "guid" => Guid.NewGuid().ToString(),
                "int" => "1",
                "" => "value",
                _ => throw new InvalidOperationException($"Unsupported route parameter {parameter.Value}."),
            });

        [GeneratedRegex(@"\{\**\w+(:(?<constraint>\w+))?\}")]
        private static partial Regex RouteParameter();
    }
}
