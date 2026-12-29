// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.Net.WebSockets;

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public class EventIsolationTests : UserAccessTestBase
    {
        private const string Handshake = "{\"protocol\":\"json\",\"version\":1}\u001e";
        private const string OwnerUsername = "owner";
        private const string MemberUsername = "member";
        private static readonly TimeSpan _eventTimeout = TimeSpan.FromSeconds(10);

        [Test]
        public async Task FileEvents_ReachOnlyTheirOwner()
        {
            await CreateMemberAsync(OwnerUsername);
            await CreateMemberAsync(MemberUsername);
            await SignInAsync(MemberUsername);
            NodeDto memberRoot = await GetRootAsync();
            using WebSocket memberEvents = await ConnectAsync();
            string? memberAuthorization = _client!.DefaultRequestHeaders.Authorization!.Parameter;
            await SignInAsync(OwnerUsername);
            using WebSocket ownerEvents = await ConnectAsync();

            await UploadTextFileAsync(await GetRootAsync(), "owner-file.txt", "owner content");
            string ownerMessages = await ReadUntilAsync(ownerEvents, "owner-file.txt");
            _client.DefaultRequestHeaders.Authorization = new("Bearer", memberAuthorization);
            await UploadTextFileAsync(memberRoot, "member-file.txt", "member content");
            string memberMessages = await ReadUntilAsync(memberEvents, "member-file.txt");

            Assert.Multiple(() =>
            {
                Assert.That(ownerMessages, Does.Contain("FileCreated"));
                Assert.That(memberMessages, Does.Contain("FileCreated"));
                Assert.That(memberMessages, Does.Not.Contain("owner-file.txt"));
            });
        }

        private async Task<WebSocket> ConnectAsync()
        {
            string authorization = _client!.DefaultRequestHeaders.Authorization!.ToString();
            WebSocketClient client = _factory!.Server.CreateWebSocketClient();
            client.ConfigureRequest = request =>
            {
                request.Headers.Authorization = authorization;
                request.Headers["X-Forwarded-For"] = "8.8.8.8";
            };
            WebSocket socket = await client.ConnectAsync(new Uri("ws://localhost/api/v1/hub/events"), CancellationToken.None);
            await socket.SendAsync(Encoding.UTF8.GetBytes(Handshake), WebSocketMessageType.Text, true, CancellationToken.None);
            await ReadUntilAsync(socket, "{}");
            return socket;
        }

        private static async Task<string> ReadUntilAsync(WebSocket socket, string expected)
        {
            using CancellationTokenSource timeout = new(_eventTimeout);
            StringBuilder messages = new();
            byte[] buffer = new byte[4096];
            while (!messages.ToString().Contains(expected, StringComparison.Ordinal))
            {
                WebSocketReceiveResult received = await socket.ReceiveAsync(buffer, timeout.Token);
                messages.Append(Encoding.UTF8.GetString(buffer, 0, received.Count));
            }
            return messages.ToString();
        }
    }
}
