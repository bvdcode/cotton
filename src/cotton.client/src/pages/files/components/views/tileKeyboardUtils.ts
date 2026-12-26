import type { FileSystemTile } from "@shared/types/FileListViewTypes";

export const getTileId = (tile: FileSystemTile): string => {
  switch (tile.kind) {
    case "folder":
      return tile.node.id;
    case "file":
      return tile.file.id;
  }
};

export const getTileName = (tile: FileSystemTile): string => {
  switch (tile.kind) {
    case "folder":
      return tile.node.name;
    case "file":
      return tile.file.name;
  }
};

export const runTileOperation = (
  tile: FileSystemTile | undefined,
  onFolder: (tile: Extract<FileSystemTile, { kind: "folder" }>) => void,
  onFile: (tile: Extract<FileSystemTile, { kind: "file" }>) => void,
): void => {
  if (!tile) {
    return;
  }

  switch (tile.kind) {
    case "folder":
      onFolder(tile);
      return;
    case "file":
      onFile(tile);
      return;
  }
};
