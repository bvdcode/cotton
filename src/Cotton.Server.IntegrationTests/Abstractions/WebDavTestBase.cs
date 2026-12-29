// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.Net.Http.Headers;

namespace Cotton.Server.IntegrationTests.Abstractions
{
    public abstract class WebDavTestBase : UserAccessTestBase
    {
        private protected const string LockBody =
            "<d:lockinfo xmlns:d=\"DAV:\"><d:lockscope><d:exclusive/></d:lockscope><d:locktype><d:write/></d:locktype></d:lockinfo>";
        private const string WebDavRoute = "/api/v1/webdav/";

        private protected async Task<HttpClient> CreateWebDavClientAsync(string username)
        {
            string token = await _client!.GetStringAsync("/api/v1/auth/webdav/token");
            return CreateWebDavClient(username, token);
        }

        private protected HttpClient CreateWebDavClient(string username, string token)
        {
            HttpClient client = _factory!.CreateClient();
            client.DefaultRequestHeaders.Add("X-Forwarded-For", "8.8.8.8");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{token}")));
            return client;
        }

        private protected static async Task<HttpResponseMessage> SendWebDavAsync(
            HttpClient client,
            string method,
            string path,
            string? body = null,
            string? destination = null,
            Dictionary<string, string>? headers = null)
        {
            using HttpRequestMessage request = new(new HttpMethod(method), WebDavRoute + path);
            if (body is not null)
            {
                request.Content = new StringContent(body);
            }
            if (destination is not null)
            {
                request.Headers.Add("Destination", $"http://localhost{WebDavRoute}{destination}");
            }
            foreach ((string name, string value) in headers ?? [])
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }
            return await client.SendAsync(request);
        }

        private protected static async Task<string> ReadWebDavFileAsync(HttpClient client, string path)
        {
            using HttpResponseMessage response = await SendWebDavAsync(client, "GET", path);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }
    }
}
