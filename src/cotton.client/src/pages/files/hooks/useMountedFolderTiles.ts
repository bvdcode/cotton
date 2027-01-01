import { useMemo } from "react";
import { useReceivedNodeSharesQuery } from "@shared/api/queries/nodeSharing";
import type {
  FileSystemTile,
  PaginationProps,
} from "@shared/types/FileListViewTypes";
import { folderListingOptions } from "../utils/folderListingOptions";
import {
  insertMountedFolders,
  matchesNameFilter,
  toMountedFolderTile,
} from "../utils/mountedFolderTiles";

interface MountedFolderTilesOptions {
  nodeId: string | null;
  ready: boolean;
  tiles: FileSystemTile[];
  pagination: PaginationProps | undefined;
}

export const useMountedFolderTiles = ({
  nodeId,
  ready,
  tiles,
  pagination,
}: MountedFolderTilesOptions) => {
  const { data: shares } = useReceivedNodeSharesQuery();
  const mounted = useMemo(
    () =>
      ready && nodeId
        ? (shares ?? [])
            .filter((share) => share.mountParentId === nodeId)
            .map(toMountedFolderTile)
        : [],
    [nodeId, ready, shares],
  );
  const serverPagination =
    pagination?.mode === "server" ? pagination : undefined;
  const sortModel = serverPagination?.query?.sortModel;
  const filterModel = serverPagination?.query?.filterModel;
  const page = serverPagination?.model?.page ?? 0;

  return useMemo(() => {
    if (mounted.length === 0) {
      return { tiles, pagination, mountedCount: 0 };
    }
    const listing = folderListingOptions(
      sortModel ?? [],
      filterModel ?? { items: [] },
    );
    const matching = mounted.filter((tile) =>
      matchesNameFilter(tile.node.name, listing),
    );
    const totalCount = (pagination?.totalCount ?? 0) + matching.length;
    return {
      tiles:
        page === 0 ? insertMountedFolders(tiles, matching, listing) : tiles,
      pagination:
        pagination?.model && totalCount <= pagination.model.pageSize
          ? { ...pagination, totalCount }
          : pagination,
      mountedCount: mounted.length,
    };
  }, [filterModel, mounted, page, pagination, sortModel, tiles]);
};
