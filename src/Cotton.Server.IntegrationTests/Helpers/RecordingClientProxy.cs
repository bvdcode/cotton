// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace Cotton.Server.IntegrationTests.Helpers
{
    public class RecordingClientProxy(
        IReadOnlyList<string> userIds,
        ConcurrentQueue<HubEvent> events) : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            foreach (string userId in userIds)
            {
                events.Enqueue(new HubEvent(Guid.Parse(userId), method, args.FirstOrDefault()));
            }
            return Task.CompletedTask;
        }
    }
}
