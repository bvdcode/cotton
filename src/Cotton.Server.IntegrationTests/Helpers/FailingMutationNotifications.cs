// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Files;
using Cotton.Nodes;
using Cotton.Server.Services;

namespace Cotton.Server.IntegrationTests.Helpers
{
    internal class FailingMutationNotifications : IEventNotificationService
    {
        public int Attempts { get; private set; }

        private Task Fail()
        {
            Attempts++;
            throw new IOException("Notification transport unavailable");
        }

        public Task NotifyFileCreatedAsync(Guid nodeFileId, CancellationToken ct = default) => Fail();
        public Task NotifyFileCreatedAsync(NodeFileManifestDto file, CancellationToken ct = default) => Fail();
        public Task NotifyFileUpdatedAsync(Guid nodeFileId, CancellationToken ct = default) => Fail();
        public Task NotifyFileUpdatedAsync(NodeFileManifestDto file, CancellationToken ct = default) => Fail();
        public Task NotifyFileDeletedAsync(Guid userId, Guid nodeFileId, Guid? parentNodeId, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyFileMovedAsync(Guid nodeFileId, Guid oldParentId, CancellationToken ct = default) => throw new InvalidOperationException("simulated failure");
        public Task NotifyFileRenamedAsync(Guid nodeFileId, CancellationToken ct = default) => Fail();
        public Task NotifyFileRenamedAsync(NodeFileManifestDto file, CancellationToken ct = default) => Fail();
        public Task NotifyFileRestoredAsync(Guid userId, Guid nodeFileId, NodeFileManifestDto? file, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyNodeCreatedAsync(Guid nodeId, CancellationToken ct = default) => Fail();
        public Task NotifyNodeCreatedAsync(Guid userId, NodeDto node, CancellationToken ct = default) => Fail();
        public Task NotifyNodeDeletedAsync(Guid userId, Guid nodeId, Guid? parentNodeId, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyNodeMovedAsync(Guid nodeId, Guid oldParentId, CancellationToken ct = default) => throw new InvalidOperationException("simulated failure");
        public Task NotifyNodeRenamedAsync(Guid nodeId, CancellationToken ct = default) => Fail();
        public Task NotifyNodeRenamedAsync(Guid userId, NodeDto node, CancellationToken ct = default) => Fail();
        public Task NotifyNodeMetadataUpdatedAsync(Guid userId, NodeDto node, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyNodeRestoredAsync(Guid userId, Guid nodeId, NodeDto? node, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyFolderContentsChangedAsync(Guid ownerId, IReadOnlyCollection<Guid> folderIds, CancellationToken ct = default) => Fail();
    }
}
