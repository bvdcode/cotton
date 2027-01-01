// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.Collections.Concurrent;
using Cotton.Server.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace Cotton.Server.IntegrationTests.Helpers
{
    public class RecordingHubContext : IHubContext<EventHub>, IHubClients
    {
        private readonly ConcurrentQueue<HubEvent> _events = [];

        public IReadOnlyList<HubEvent> Events => [.. _events];

        public IHubClients Clients => this;

        public IGroupManager Groups => throw new NotSupportedException();

        public IClientProxy All => throw new NotSupportedException();

        public void Clear() => _events.Clear();

        public IClientProxy User(string userId) => Users([userId]);

        public IClientProxy Users(IReadOnlyList<string> userIds) => new RecordingClientProxy(userIds, _events);

        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

        public IClientProxy Client(string connectionId) => throw new NotSupportedException();

        IClientProxy IHubClients<IClientProxy>.Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();

        public IClientProxy Group(string groupName) => throw new NotSupportedException();

        IClientProxy IHubClients<IClientProxy>.Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();

        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds)
            => throw new NotSupportedException();
    }
}
