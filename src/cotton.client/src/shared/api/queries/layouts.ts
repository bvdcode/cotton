import { useDecryptedNodes } from "../../crypto/useDecryptedNodes";
import { useQuery, type QueryClient } from "@tanstack/react-query";
import { layoutsApi, type LayoutStatsDto, type NodeDto } from "../layoutsApi";
import type { NodeFileManifestDto } from "../nodesApi";
import type { PreviewUpdates } from "../../signalr";
import { queryKeys } from "./queryKeys";

const DEFAULT_RECENT_COUNT = 15;

const requireLayoutId = (
  layoutId: string | null | undefined,
  queryName: string,
): string => {
  if (!layoutId) {
    throw new Error(`${queryName} requires a layoutId`);
  }

  return layoutId;
};

export const useRootNodeQuery = () =>
  useQuery<NodeDto>({
    queryKey: queryKeys.layouts.root(),
    queryFn: () => layoutsApi.resolve(),
  });

export const useLayoutStatsQuery = (layoutId: string | null | undefined) =>
  useQuery<LayoutStatsDto>({
    queryKey: queryKeys.layouts.stats(layoutId ?? ""),
    queryFn: () =>
      layoutsApi.getStats(requireLayoutId(layoutId, "useLayoutStatsQuery")),
    enabled: !!layoutId,
  });

export const useRecentFilesQuery = (
  layoutId: string | null | undefined,
  count = DEFAULT_RECENT_COUNT,
  filters?: {
    contentTypes?: readonly string[];
    excludedContentTypes?: readonly string[];
    excludeClientEncrypted?: boolean;
    enabled?: boolean;
  },
) =>
  useQuery<NodeFileManifestDto[]>({
    queryKey: queryKeys.layouts.recentFiltered(
      layoutId ?? "",
      count,
      filters?.contentTypes ?? [],
      filters?.excludedContentTypes ?? [],
      filters?.excludeClientEncrypted ?? false,
    ),
    queryFn: () =>
      layoutsApi.getRecentFiles(
        requireLayoutId(layoutId, "useRecentFilesQuery"),
        count,
        {
          contentTypes: filters?.contentTypes,
          excludedContentTypes: filters?.excludedContentTypes,
          excludeClientEncrypted: filters?.excludeClientEncrypted,
        },
      ),
    enabled: Boolean(layoutId) && filters?.enabled !== false,
  });

export const usePinnedFoldersQuery = (
  nodeIds: readonly string[],
  enabled = true,
) => {
  const query = useQuery<NodeDto[]>({
    queryKey: queryKeys.layouts.pinnedFolders(nodeIds),
    queryFn: () => layoutsApi.resolveOwnedNodes(nodeIds),
    enabled: enabled && nodeIds.length > 0,
  });
  const nodes = useDecryptedNodes(query.data ?? EMPTY_NODES);
  return { ...query, data: query.data ? nodes : undefined };
};

const EMPTY_NODES: NodeDto[] = [];

export const updateRecentFilePreviews = (
  queryClient: QueryClient,
  previews: PreviewUpdates,
): void => {
  queryClient.setQueriesData<NodeFileManifestDto[]>(
    { queryKey: queryKeys.layouts.recentAll() },
    (files) => {
      let changed = false;
      const updated = files?.map((file) => {
        const previewHashEncryptedHex = previews.get(file.nodeId)?.get(file.id);
        if (
          previewHashEncryptedHex === undefined ||
          file.previewHashEncryptedHex === previewHashEncryptedHex
        ) {
          return file;
        }
        changed = true;
        return { ...file, previewHashEncryptedHex };
      });
      return changed ? updated : files;
    },
  );
};

export const clearLayoutsCaches = (queryClient: QueryClient): void => {
  queryClient.removeQueries({ queryKey: queryKeys.layouts.all() });
};

export const invalidateLayoutOverview = async (
  queryClient: QueryClient,
): Promise<void> => {
  await Promise.all([
    queryClient.invalidateQueries({
      queryKey: queryKeys.layouts.all(),
      predicate: ({ queryKey }) => queryKey[1] !== "root",
    }),
    queryClient.invalidateQueries({
      queryKey: queryKeys.storageQuota.all(),
    }),
  ]);
};
