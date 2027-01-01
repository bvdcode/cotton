// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Services;

namespace Cotton.Server.Handlers.Sharing
{
    internal static class MountParentNotificationExtensions
    {
        public static async Task NotifyMountParentsChangedAsync(
            this IEventNotificationService notifications,
            IReadOnlyDictionary<Guid, Guid[]> parentIdsByUser)
        {
            foreach ((Guid userId, Guid[] parentIds) in parentIdsByUser)
            {
                await notifications.NotifyFolderContentsChangedAsync(userId, parentIds, CancellationToken.None);
            }
        }
    }
}
