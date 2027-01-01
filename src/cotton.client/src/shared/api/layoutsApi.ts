import { httpClient } from "./httpClient";
import { InterfaceLayoutType } from "./types/InterfaceLayoutType";
import type { NodeFileManifestDto } from "./nodesApi";
import { applyDisplayMetaToFiles } from "../crypto/displayMeta";
import { getValidated, parseValidated } from "./httpClient";
import { z } from "zod";
import { baseDtoSchema } from "./schemas/node";

export { InterfaceLayoutType };

export type Guid = string;

export interface BaseDto {
  id: Guid;
  createdAt: string;
  updatedAt: string;
}

export interface NodeDto extends BaseDto {
  layoutId: Guid;
  parentId: Guid | null;
  name: string;
  metadata: Record<string, string>;
}

export interface LayoutStatsDto {
  layoutId: Guid;
  nodeCount: number;
  fileCount: number;
  sizeBytes: number;
}

export interface LayoutSearchResultDto {
  orderedIds: Guid[];
  ancestors?: NodeDto[];
  nodes: NodeDto[];
  files: NodeFileManifestDto[];
  nodePaths: Record<string, string>;
  filePaths: Record<string, string>;
}

export interface LayoutSearchResult {
  data: LayoutSearchResultDto;
  totalCount: number;
}

const nodeSharePermissionSchema = z.enum(["Viewer", "Editor"]);

export type NodeSharePermission = z.infer<typeof nodeSharePermissionSchema>;

const nodeUserShareSchema = baseDtoSchema.extend({
  nodeId: z.string(),
  userId: z.string(),
  username: z.string(),
  permission: nodeSharePermissionSchema,
  nodeName: z.string(),
  ownerId: z.string(),
  ownerUsername: z.string(),
});

export type NodeUserShareDto = z.infer<typeof nodeUserShareSchema>;

const receivedNodeShareSchema = nodeUserShareSchema.extend({
  nodeCreatedAt: z.string(),
  nodeUpdatedAt: z.string(),
  mountParentId: z.string().nullable(),
  mountName: z.string().nullable(),
});

export type ReceivedNodeShareDto = z.infer<typeof receivedNodeShareSchema>;

const joinResolverPath = (path: string): string => {
  // Backend has two routes:
  //  - GET /layouts/resolver
  //  - GET /layouts/resolver/{*path}
  // We want to keep slashes as path separators but still URL-encode each segment.
  const parts = path.split("/").filter((p) => p.length > 0);
  const encoded = parts.map((p) => encodeURIComponent(p));
  return encoded.join("/");
};

export const layoutsApi = {
  resolve: async (options?: {
    path?: string | null;
    signal?: AbortSignal;
    nodeType?: string;
  }): Promise<NodeDto> => {
    const path = options?.path ?? null;
    const nodeType = options?.nodeType;

    if (path == null || path.trim().length === 0) {
      const response = await httpClient.get<NodeDto>("layouts/resolver", {
        params: nodeType ? { nodeType } : undefined,
        signal: options?.signal,
      });
      return response.data;
    }

    const normalized = joinResolverPath(path);
    const response = await httpClient.get<NodeDto>(
      `/layouts/resolver/${normalized}`,
    );
    return response.data;
  },

  getStats: async (layoutId: Guid): Promise<LayoutStatsDto> => {
    const response = await httpClient.get<LayoutStatsDto>(
      `/layouts/${layoutId}/stats`,
    );
    return response.data;
  },

  search: async (options: {
    layoutId: Guid;
    query: string;
    page?: number;
    pageSize?: number;
    deep?: boolean;
    currentNodeId?: Guid;
    signal?: AbortSignal;
  }): Promise<LayoutSearchResult> => {
    const {
      layoutId,
      query,
      page = 1,
      pageSize = 20,
      deep = false,
      currentNodeId,
      signal,
    } = options;

    const response = await httpClient.get<LayoutSearchResultDto>(
      `/layouts/${layoutId}/search`,
      {
        params: { query: query.trim(), page, pageSize, deep, currentNodeId },
        signal,
      },
    );

    const headerRaw = response.headers["x-total-count"];
    const totalCount = headerRaw ? parseInt(headerRaw, 10) : 0;

    return { data: response.data, totalCount };
  },
  getNodeShareLink: async (
    nodeId: Guid,
    expireAfterMinutes: number | null = 1440,
    customToken?: string,
    allowUpload = false,
    hideFolderContent = false,
    replacedToken?: string,
  ): Promise<string> => {
    const response = await httpClient.get<string>(
      `/layouts/nodes/${nodeId}/share-link`,
      {
        // An empty query value binds to null; Axios omits literal null values.
        params: {
          expireAfterMinutes: expireAfterMinutes ?? "",
          ...(customToken?.trim() ? { customToken: customToken.trim() } : {}),
          allowUpload,
          hideFolderContent,
          replacedToken,
        },
      },
    );
    return response.data;
  },

  getRecentFiles: async (
    layoutId: Guid,
    count = 3,
    filters?: {
      contentTypes?: readonly string[];
      excludedContentTypes?: readonly string[];
      excludeClientEncrypted?: boolean;
    },
  ): Promise<NodeFileManifestDto[]> => {
    const response = await httpClient.get<NodeFileManifestDto[]>(
      `/layouts/${layoutId}/recent`,
      {
        params: {
          count,
          contentType: filters?.contentTypes,
          excludeContentType: filters?.excludedContentTypes,
          excludeClientEncrypted: filters?.excludeClientEncrypted,
        },
        paramsSerializer: { indexes: null },
      },
    );
    return await applyDisplayMetaToFiles(response.data);
  },

  resolveOwnedNodes: async (nodeIds: readonly Guid[]): Promise<NodeDto[]> => {
    const response = await httpClient.post<NodeDto[]>(
      "/layouts/nodes/resolve",
      nodeIds,
    );
    return response.data;
  },

  listSharedWithMe: async (
    signal?: AbortSignal,
  ): Promise<ReceivedNodeShareDto[]> =>
    getValidated("/layouts/shared-with-me", z.array(receivedNodeShareSchema), {
      signal,
    }),

  mountSharedNode: async (
    nodeId: Guid,
    parentId: Guid,
    name?: string,
  ): Promise<ReceivedNodeShareDto> => {
    const url = `/layouts/nodes/${nodeId}/mount`;
    const response = await httpClient.put(url, { parentId, name });
    return parseValidated(url, response.data, receivedNodeShareSchema);
  },

  unmountSharedNode: async (nodeId: Guid): Promise<void> => {
    await httpClient.delete(`/layouts/nodes/${nodeId}/mount`);
  },

  listGrantedShares: async (
    signal?: AbortSignal,
  ): Promise<NodeUserShareDto[]> =>
    getValidated("/layouts/shared-by-me", z.array(nodeUserShareSchema), {
      signal,
    }),

  listNodeShares: async (
    nodeId: Guid,
    signal?: AbortSignal,
  ): Promise<NodeUserShareDto[]> =>
    getValidated(
      `/layouts/nodes/${nodeId}/shares`,
      z.array(nodeUserShareSchema),
      {
        signal,
      },
    ),

  setNodeShare: async (
    nodeId: Guid,
    username: string,
    permission: NodeSharePermission,
  ): Promise<NodeUserShareDto> => {
    const url = `/layouts/nodes/${nodeId}/shares`;
    const response = await httpClient.put(url, { username, permission });
    return parseValidated(url, response.data, nodeUserShareSchema);
  },

  removeNodeShare: async (nodeId: Guid, userId: Guid): Promise<void> => {
    await httpClient.delete(`/layouts/nodes/${nodeId}/shares/${userId}`);
  },
};
