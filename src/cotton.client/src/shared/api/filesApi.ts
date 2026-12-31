import { httpClient, parseValidated } from "./httpClient";
import type { JsonValue } from "../types/json";
import type { Guid } from "./layoutsApi";
import type {
  NodeFileManifestDto,
  RestoreOptions,
  RestoreOutcomeDto,
} from "./nodesApi";
import { nodeFileManifestSchema } from "./schemas/node";
import { z } from "zod";

const downloadLinkInFlight = new Map<string, Promise<string>>();

const requestFileLink = (
  key: string,
  request: () => Promise<string>,
): Promise<string> => {
  const existing = downloadLinkInFlight.get(key);
  if (existing) {
    return existing;
  }
  const promise = request().finally(() => {
    downloadLinkInFlight.delete(key);
  });
  downloadLinkInFlight.set(key, promise);
  return promise;
};

export interface CreateFileFromChunksRequest {
  nodeId: Guid;
  chunkHashes: string[];
  name: string;
  contentType: string;
  hash: string | null;
  originalNodeFileId?: Guid | null;
  metadata?: Record<string, string>;
}

export interface RenameFileRequest {
  name: string;
}

export type UpdateFileMetadataRequest = Record<string, string>;

export interface MoveFileRequest {
  parentId: Guid;
  name?: string;
  overwrite?: boolean;
  metadata?: Record<string, string>;
}

export interface DuplicateFilePair {
  sourceId: Guid;
  targetId: Guid;
  fileManifestId: Guid;
}

export interface FileVersionDto {
  id: Guid;
  nodeFileId: Guid;
  fileManifestId: Guid;
  name: string;
  contentType: string;
  sizeBytes: number;
  createdAt: string;
  versionNumber: number;
  isCurrent: boolean;
  isOriginal: boolean;
  canDelete: boolean;
}

export const filesApi = {
  mergeDuplicates: async (request: {
    sourceParentId: Guid;
    targetParentId: Guid;
    files: DuplicateFilePair[];
    removeSource: boolean;
  }): Promise<number> => {
    const url = "/files/merge-duplicates";
    const response = await httpClient.post<JsonValue>(url, request);
    return parseValidated(
      url,
      response.data,
      z.number().int().min(0).max(request.files.length),
    );
  },

  copyFile: async (
    fileId: Guid,
    request: MoveFileRequest,
  ): Promise<NodeFileManifestDto> => {
    const url = `/files/${fileId}/copy`;
    const response = await httpClient.post<JsonValue>(url, request);
    return parseValidated(url, response.data, nodeFileManifestSchema);
  },

  createFromChunks: async (
    request: CreateFileFromChunksRequest,
  ): Promise<NodeFileManifestDto> => {
    const url = "files/from-chunks";
    const response = await httpClient.post<JsonValue>(url, request);
    return parseValidated(url, response.data, nodeFileManifestSchema);
  },

  updateFileContent: async (
    nodeFileId: Guid,
    request: CreateFileFromChunksRequest,
  ): Promise<NodeFileManifestDto> => {
    const url = `files/${nodeFileId}/update-content`;
    const response = await httpClient.patch<JsonValue>(url, request);
    return parseValidated(url, response.data, nodeFileManifestSchema);
  },

  getDownloadLink: (
    nodeFileId: Guid,
    expireAfterMinutes = 1440,
  ): Promise<string> =>
    requestFileLink(
      JSON.stringify(["download", nodeFileId, expireAfterMinutes]),
      () =>
        httpClient
          .post<string>(`files/${nodeFileId}/download-token`, undefined, {
            params: { expireAfterMinutes },
          })
          .then((response) => response.data),
    ),

  getShareLink: (
    nodeFileId: Guid,
    expireAfterMinutes: number | null,
    customToken?: string,
    replacedToken?: string,
  ): Promise<string> => {
    const token = customToken?.trim();
    return requestFileLink(
      JSON.stringify([
        "share",
        nodeFileId,
        expireAfterMinutes,
        token,
        replacedToken,
      ]),
      () =>
        httpClient
          .get<string>(`files/${nodeFileId}/download-link`, {
            params: {
              expireAfterMinutes: expireAfterMinutes ?? "",
              ...(token ? { customToken: token } : {}),
              replacedToken,
            },
          })
          .then((response) => response.data),
    );
  },

  deleteFile: async (nodeFileId: Guid, skipTrash = false): Promise<void> => {
    await httpClient.delete(`files/${nodeFileId}`, {
      params: skipTrash ? { skipTrash: true } : undefined,
    });
  },

  listVersions: async (nodeFileId: Guid): Promise<FileVersionDto[]> => {
    const response = await httpClient.get<FileVersionDto[]>(
      `files/${nodeFileId}/versions`,
    );
    return response.data;
  },

  restoreVersion: async (
    nodeFileId: Guid,
    versionId: Guid,
  ): Promise<NodeFileManifestDto> => {
    const response = await httpClient.post<NodeFileManifestDto>(
      `files/${nodeFileId}/versions/${versionId}/restore`,
    );
    return response.data;
  },

  deleteVersion: async (nodeFileId: Guid, versionId: Guid): Promise<void> => {
    await httpClient.delete(`files/${nodeFileId}/versions/${versionId}`);
  },

  getVersionDownloadLink: async (
    nodeFileId: Guid,
    versionId: Guid,
    expireAfterMinutes = 1440,
  ): Promise<string> => {
    const response = await httpClient.get<string>(
      `files/${nodeFileId}/versions/${versionId}/download-link`,
      { params: { expireAfterMinutes } },
    );
    return response.data;
  },

  renameFile: async (
    nodeFileId: Guid,
    request: RenameFileRequest,
  ): Promise<void> => {
    await httpClient.patch(`/files/${nodeFileId}/rename`, request);
  },

  updateFileMetadata: async (
    nodeFileId: Guid,
    request: UpdateFileMetadataRequest,
  ): Promise<NodeFileManifestDto> => {
    const url = `/files/${nodeFileId}/metadata`;
    const response = await httpClient.patch<JsonValue>(url, request);
    return parseValidated(url, response.data, nodeFileManifestSchema);
  },

  extractFileMetadata: async (
    nodeFileId: Guid,
  ): Promise<NodeFileManifestDto> => {
    const url = `/files/${nodeFileId}/metadata/extract`;
    const response = await httpClient.post(url);
    return parseValidated(url, response.data, nodeFileManifestSchema);
  },

  moveFile: async (
    nodeFileId: Guid,
    request: MoveFileRequest,
  ): Promise<NodeFileManifestDto> => {
    const url = `/files/${nodeFileId}/move`;
    const response = await httpClient.patch<JsonValue>(url, request);
    return parseValidated(url, response.data, nodeFileManifestSchema);
  },

  restoreFile: async (
    nodeFileId: Guid,
    options: RestoreOptions = {},
  ): Promise<RestoreOutcomeDto> => {
    const response = await httpClient.post<RestoreOutcomeDto>(
      `/files/${nodeFileId}/restore`,
      {
        createMissingParents: options.createMissingParents ?? false,
        overwrite: options.overwrite ?? false,
      },
    );
    return response.data;
  },
};
