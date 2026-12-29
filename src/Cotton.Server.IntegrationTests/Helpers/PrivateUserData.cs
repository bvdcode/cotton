// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Routines;

namespace Cotton.Server.IntegrationTests.Helpers
{
    public record PrivateUserData(
        Guid UserId,
        string Marker,
        NodeDto Root,
        NodeDto Folder,
        NodeDto Nested,
        NodeFileManifestDto File,
        Guid VersionId,
        string ChunkHash,
        NodeDto TrashedFolder,
        NodeFileManifestDto TrashedFile,
        Guid FileLinkId,
        Guid FolderLinkId,
        RoutineDto Routine,
        Guid NotificationId,
        Guid PasskeyId,
        Guid IdentityId,
        string SessionId);
}
