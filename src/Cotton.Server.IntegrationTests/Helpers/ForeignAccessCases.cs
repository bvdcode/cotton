// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models.Enums;
using Cotton.Server.Models.Requests;

namespace Cotton.Server.IntegrationTests.Helpers
{
    public static class ForeignAccessCases
    {
        private const string Files = "api/v1/files";
        private const string File = Files + "/{nodeFileId:guid}";
        private const string Version = File + "/versions/{versionId:guid}";
        private const string Layouts = "api/v1/layouts";
        private const string Node = Layouts + "/nodes/{nodeId:guid}";
        private const string Routine = "api/v1/routines/{id:guid}";
        private const string Passkey = "api/v1/auth/passkeys/{credentialId:guid}";

        public static IReadOnlyList<ForeignAccessCase> Create(
            PrivateUserData foreign,
            NodeDto ownFolder,
            NodeFileManifestDto ownFile,
            string ownChunkHash)
        {
            return
            [
                .. CreateFileCases(foreign, ownFolder, ownFile, ownChunkHash),
                .. CreateVersionCases(foreign),
                .. CreateNodeCases(foreign, ownFolder),
                .. CreateLayoutCases(foreign, ownFolder),
                .. CreateSelectionCases(foreign, ownFolder, ownFile),
                .. CreateAccountCases(foreign, ownFolder),
            ];
        }

        private static IEnumerable<ForeignAccessCase> CreateFileCases(
            PrivateUserData foreign,
            NodeDto ownFolder,
            NodeFileManifestDto ownFile,
            string ownChunkHash)
        {
            string path = $"/api/v1/files/{foreign.File.Id}";
            string trashedPath = $"/api/v1/files/{foreign.TrashedFile.Id}";
            string ownPath = $"/api/v1/files/{ownFile.Id}";
            Dictionary<string, string?> metadata = new() { ["custom"] = "changed" };

            yield return new(new("GET", File + "/content"), $"{path}/content");
            yield return new(new("GET", File + "/content"), $"{trashedPath}/content");
            yield return new(new("GET", File + "/download-link"), $"{path}/download-link");
            yield return new(new("POST", File + "/download-token"), $"{path}/download-token");
            yield return new(new("PATCH", File + "/metadata"), $"{path}/metadata", metadata);
            yield return new(new("POST", File + "/metadata/extract"), $"{path}/metadata/extract");
            yield return new(new("PATCH", File + "/rename"), $"{path}/rename", new RenameFileRequestDto { Name = "renamed.txt" });
            yield return new(new("PATCH", File + "/move"), $"{path}/move", new MoveFileRequestDto { ParentId = ownFolder.Id });
            yield return new(new("PATCH", File + "/move"), $"{ownPath}/move", new MoveFileRequestDto { ParentId = foreign.Folder.Id });
            yield return new(new("POST", File + "/copy"), $"{path}/copy", new CopyItemRequestDto { ParentId = ownFolder.Id });
            yield return new(new("POST", File + "/copy"), $"{ownPath}/copy", new CopyItemRequestDto { ParentId = foreign.Folder.Id });
            yield return new(new("PATCH", File + "/update-content"), $"{path}/update-content",
                CreateContent(foreign.Folder.Id, foreign.File.Name, ownChunkHash));
            yield return new(new("PATCH", File + "/update-content"), $"{ownPath}/update-content",
                CreateContent(ownFolder.Id, ownFile.Name, foreign.ChunkHash));
            yield return new(new("DELETE", File), path);
            yield return new(new("DELETE", File), $"{path}?skipTrash=true");
            yield return new(new("DELETE", File), $"{trashedPath}?skipTrash=true");
            yield return new(new("POST", File + "/restore"), $"{trashedPath}/restore", new RestoreItemRequestDto());
            yield return new(new("POST", Files + "/from-chunks"), "/api/v1/files/from-chunks",
                CreateContent(foreign.Folder.Id, "planted.txt", ownChunkHash));
            yield return new(new("POST", Files + "/from-chunks"), "/api/v1/files/from-chunks",
                CreateContent(ownFolder.Id, "stolen.txt", foreign.ChunkHash));
        }

        private static IEnumerable<ForeignAccessCase> CreateVersionCases(PrivateUserData foreign)
        {
            string path = $"/api/v1/files/{foreign.File.Id}/versions";
            string versionPath = $"{path}/{foreign.VersionId}";

            yield return new(new("GET", File + "/versions"), path);
            yield return new(new("GET", Version + "/download-link"), $"{versionPath}/download-link");
            yield return new(new("POST", Version + "/restore"), $"{versionPath}/restore");
            yield return new(new("DELETE", Version), versionPath);
        }

        private static IEnumerable<ForeignAccessCase> CreateNodeCases(PrivateUserData foreign, NodeDto ownFolder)
        {
            string path = $"/api/v1/layouts/nodes/{foreign.Folder.Id}";
            string rootPath = $"/api/v1/layouts/nodes/{foreign.Root.Id}";
            string trashedPath = $"/api/v1/layouts/nodes/{foreign.TrashedFolder.Id}";
            string ownPath = $"/api/v1/layouts/nodes/{ownFolder.Id}";
            Dictionary<string, string?> metadata = new() { ["custom"] = "changed" };

            yield return new(new("GET", Node), path);
            yield return new(new("GET", Node), rootPath);
            yield return new(new("GET", Node + "/ancestors"), $"{path}/ancestors");
            yield return new(new("GET", Node + "/children"), $"{path}/children");
            yield return new(new("GET", Node + "/children"), $"{rootPath}/children?depth=1");
            yield return new(new("GET", Node + "/children"), $"{trashedPath}/children?nodeType=Trash");
            yield return new(new("GET", Node + "/children/stats"), $"{path}/children/stats");
            yield return new(new("GET", Node + "/folders"), $"{path}/folders");
            yield return new(new("GET", Node + "/stats"), $"{path}/stats?recursive=true");
            yield return new(new("GET", Node + "/share-link"), $"{path}/share-link");
            yield return new(new("GET", Node + "/shares"), $"{path}/shares");
            yield return new(new("PUT", Node + "/shares"), $"{path}/shares",
                new GrantNodeUserShareRequestDto("owner", NodeUserSharePermission.Viewer));
            yield return new(new("DELETE", Node + "/shares/{userId:guid}"),
                $"{path}/shares/{foreign.UserId}");
            yield return new(new("PUT", Node + "/mount"), $"/api/v1/layouts/nodes/{foreign.Nested.Id}/mount",
                new MountSharedNodeRequestDto(ownFolder.Id, Name: null));
            yield return new(new("DELETE", Node + "/mount"), $"/api/v1/layouts/nodes/{foreign.Nested.Id}/mount");
            yield return new(new("POST", Node + "/sibling-names"), $"{path}/sibling-names",
                new SiblingNameLookupRequestDto { Names = [foreign.File.Name], IncludeTakenNamesOnConflict = true });
            yield return new(new("PATCH", Node + "/metadata"), $"{path}/metadata", metadata);
            yield return new(new("PATCH", Node + "/metadata/bulk"), $"{path}/metadata/bulk?includeDescendants=true", metadata);
            yield return new(new("PATCH", Node + "/rename"), $"{path}/rename", new RenameNodeRequestDto { Name = "renamed" });
            yield return new(new("PATCH", Node + "/move"), $"{path}/move", new MoveNodeRequestDto { ParentId = ownFolder.Id });
            yield return new(new("PATCH", Node + "/move"), $"{ownPath}/move", new MoveNodeRequestDto { ParentId = foreign.Folder.Id });
            yield return new(new("POST", Node + "/copy"), $"{path}/copy", new CopyItemRequestDto { ParentId = ownFolder.Id });
            yield return new(new("POST", Node + "/copy"), $"{ownPath}/copy", new CopyItemRequestDto { ParentId = foreign.Folder.Id });
            yield return new(new("DELETE", Node), path);
            yield return new(new("DELETE", Node), $"{path}?skipTrash=true");
            yield return new(new("DELETE", Node), $"{trashedPath}?skipTrash=true");
            yield return new(new("POST", Node + "/restore"), $"{trashedPath}/restore", new RestoreItemRequestDto());
            yield return new(new("PUT", Layouts + "/nodes"), "/api/v1/layouts/nodes",
                new CreateNodeRequestDto { ParentId = foreign.Folder.Id, Name = "planted" });
        }

        private static IEnumerable<ForeignAccessCase> CreateLayoutCases(PrivateUserData foreign, NodeDto ownFolder)
        {
            string path = $"/api/v1/layouts/{foreign.Root.LayoutId}";
            string ownPath = $"/api/v1/layouts/{ownFolder.LayoutId}";

            yield return new(new("GET", Layouts + "/{layoutId:guid}/recent"), $"{path}/recent",
                Expected: HttpStatusCode.OK);
            yield return new(new("GET", Layouts + "/{layoutId:guid}/stats"), $"{path}/stats");
            yield return new(new("GET", Layouts + "/{layoutId:guid}/search"), $"{path}/search?query={foreign.Marker}",
                Expected: HttpStatusCode.OK);
            yield return new(new("GET", Layouts + "/{layoutId:guid}/search"),
                $"{ownPath}/search?query={foreign.Marker}&currentNodeId={foreign.Folder.Id}", Expected: HttpStatusCode.OK);
            yield return new(new("POST", Layouts + "/nodes/resolve"), "/api/v1/layouts/nodes/resolve",
                new[] { foreign.Root.Id, foreign.Folder.Id, foreign.TrashedFolder.Id }, HttpStatusCode.OK);
        }

        private static IEnumerable<ForeignAccessCase> CreateSelectionCases(
            PrivateUserData foreign,
            NodeDto ownFolder,
            NodeFileManifestDto ownFile)
        {
            List<BatchItemRequestDto> items =
            [
                new() { Id = foreign.Folder.Id, Kind = BatchItemKind.Folder },
                new() { Id = foreign.File.Id, Kind = BatchItemKind.File },
                new() { Id = foreign.TrashedFolder.Id, Kind = BatchItemKind.Folder },
                new() { Id = foreign.TrashedFile.Id, Kind = BatchItemKind.File },
            ];

            yield return new(new("POST", "api/v1/items/delete"), "/api/v1/items/delete",
                new BatchItemsRequestDto { Items = items }, HttpStatusCode.OK);
            yield return new(new("POST", "api/v1/items/delete"), "/api/v1/items/delete",
                new BatchItemsRequestDto { Items = items, SkipTrash = true }, HttpStatusCode.OK);
            yield return new(new("POST", "api/v1/items/restore"), "/api/v1/items/restore",
                new BatchItemsRequestDto { Items = items }, HttpStatusCode.OK);
            yield return new(new("POST", "api/v1/archives/download-link"), "/api/v1/archives/download-link",
                new CreateArchiveDownloadLinkRequest { FileIds = [ownFile.Id, foreign.File.Id] });
            yield return new(new("POST", "api/v1/archives/download-link"), "/api/v1/archives/download-link",
                new CreateArchiveDownloadLinkRequest { NodeIds = [ownFolder.Id, foreign.Folder.Id] });
            yield return new(new("POST", Files + "/merge-duplicates"), "/api/v1/files/merge-duplicates",
                new MergeDuplicateFilesRequestDto(foreign.Folder.Id, ownFolder.Id,
                    [new MergeDuplicateFileDto(foreign.File.Id, ownFile.Id, foreign.File.FileManifestId)], true));
            yield return new(new("GET", "api/v1/chunks/{hash}/exists"), $"/api/v1/chunks/{foreign.ChunkHash}/exists",
                Expected: HttpStatusCode.OK);
        }

        private static IEnumerable<ForeignAccessCase> CreateAccountCases(PrivateUserData foreign, NodeDto ownFolder)
        {
            string routinePath = $"/api/v1/routines/{foreign.Routine.Id}";
            string passkeyPath = $"/api/v1/auth/passkeys/{foreign.PasskeyId}";

            yield return new(new("GET", Routine + "/runs"), $"{routinePath}/runs");
            yield return new(new("POST", Routine + "/run"), $"{routinePath}/run");
            yield return new(new("PUT", Routine), routinePath,
                UserAccessData.CreateRoutineDraft(ownFolder.Id, "changed"));
            yield return new(new("DELETE", Routine), routinePath);
            yield return new(new("POST", "api/v1/routines"), "/api/v1/routines",
                UserAccessData.CreateRoutineDraft(foreign.Folder.Id, "planted"));
            yield return new(new("POST", "api/v1/share-links/{kind}/{id:guid}/revoke"), $"/api/v1/share-links/File/{foreign.FileLinkId}/revoke");
            yield return new(new("POST", "api/v1/share-links/{kind}/{id:guid}/revoke"), $"/api/v1/share-links/Folder/{foreign.FolderLinkId}/revoke");
            yield return new(new("PATCH", "api/v1/notifications/{id:guid}/read"), $"/api/v1/notifications/{foreign.NotificationId}/read",
                Expected: HttpStatusCode.OK);
            yield return new(new("PUT", Passkey), passkeyPath, new RenamePasskeyRequestDto { Label = "renamed" });
            yield return new(new("DELETE", Passkey), passkeyPath);
            yield return new(new("DELETE", "api/v1/auth/oidc/links/{identityId:guid}"), $"/api/v1/auth/oidc/links/{foreign.IdentityId}");
            yield return new(new("DELETE", "api/v1/auth/sessions/{sessionId}"), $"/api/v1/auth/sessions/{foreign.SessionId}",
                Expected: HttpStatusCode.OK);
        }

        private static CreateFileFromChunksRequestDto CreateContent(Guid nodeId, string name, string chunkHash) => new()
        {
            NodeId = nodeId,
            Name = name,
            ContentType = "text/plain",
            ChunkHashes = [chunkHash],
            Hash = chunkHash,
        };
    }
}
