import type { ReceivedNodeShareDto } from "@shared/api/layoutsApi";
import type { DirectoryListingOptions } from "@shared/api/types/DirectoryListingOptions";
import type {
  FileSystemTile,
  FolderTile,
} from "@shared/types/FileListViewTypes";
import { compareNames } from "@shared/utils/compareNames";
import { getFileNameKey } from "@shared/utils/fileNameUtils";

export const toMountedFolderTile = (
  share: ReceivedNodeShareDto,
): FolderTile => ({
  kind: "folder",
  mountedFrom: share.ownerUsername,
  node: {
    id: share.nodeId,
    parentId: share.mountParentId,
    layoutId: "",
    name: share.mountName ?? share.nodeName,
    metadata: {},
    createdAt: share.nodeCreatedAt,
    updatedAt: share.nodeUpdatedAt,
  },
});

export const matchesNameFilter = (
  name: string,
  listing: DirectoryListingOptions,
): boolean => {
  if (!listing.filterOperator) {
    return true;
  }
  if (listing.filterBy !== "Name") {
    return false;
  }
  const key = getFileNameKey(name);
  const value = getFileNameKey(listing.filterValue ?? "");
  switch (listing.filterOperator) {
    case "Contains":
      return key.includes(value);
    case "DoesNotContain":
      return !key.includes(value);
    case "Equals":
      return key === value;
    case "DoesNotEqual":
      return key !== value;
    case "StartsWith":
      return key.startsWith(value);
    case "EndsWith":
      return key.endsWith(value);
    case "IsAnyOf":
      return (listing.filterValues ?? []).some(
        (item) => getFileNameKey(item) === key,
      );
    case "IsNotEmpty":
      return true;
    case "IsEmpty":
    case "GreaterThan":
    case "GreaterThanOrEqual":
    case "LessThan":
    case "LessThanOrEqual":
      return false;
  }
};

export const insertMountedFolders = (
  tiles: FileSystemTile[],
  mounted: FolderTile[],
  listing: DirectoryListingOptions,
): FileSystemTile[] => {
  if (listing.sortBy && listing.sortBy !== "Name") {
    return [...mounted, ...tiles];
  }
  const direction = listing.descending ? -1 : 1;
  const result = [...tiles];
  for (const folder of mounted) {
    const index = result.findIndex(
      (tile) =>
        tile.kind === "file" ||
        direction * compareNames(tile.node.name, folder.node.name) > 0,
    );
    result.splice(index < 0 ? result.length : index, 0, folder);
  }
  return result;
};
