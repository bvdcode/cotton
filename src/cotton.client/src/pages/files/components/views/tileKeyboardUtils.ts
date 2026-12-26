import type { FileSystemTile } from "@shared/types/FileListViewTypes";

export type TileKeyboardAction =
  | { kind: "back" }
  | { kind: "rename" }
  | { kind: "delete" }
  | { kind: "activate" }
  | { kind: "navigate"; delta: number };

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

export const getTileKeyboardAction = (
  key: string,
  columns: number,
  hasFocusedTile: boolean,
): TileKeyboardAction | null => {
  switch (key) {
    case "Backspace":
      return { kind: "back" };
    case "F2":
      return { kind: "rename" };
    case "Delete":
      return { kind: "delete" };
    case "Enter":
      return hasFocusedTile ? null : { kind: "activate" };
    case "ArrowLeft":
      return { kind: "navigate", delta: -1 };
    case "ArrowRight":
      return { kind: "navigate", delta: 1 };
    case "ArrowUp":
      return { kind: "navigate", delta: -columns };
    case "ArrowDown":
      return { kind: "navigate", delta: columns };
    default:
      return null;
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
