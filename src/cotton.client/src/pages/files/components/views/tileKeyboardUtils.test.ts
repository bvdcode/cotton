import { describe, expect, it, vi } from "vitest";
import { createFile, createFolder } from "../../../../test/fileFixtures";
import type { FileSystemTile } from "../../../../shared/types/FileListViewTypes";
import { getTileId, getTileName, runTileOperation } from "./tileKeyboardUtils";

const folderTile: FileSystemTile = {
  kind: "folder",
  node: createFolder({ id: "folder-1", name: "Folder" }),
};

const fileTile: FileSystemTile = {
  kind: "file",
  file: createFile({ id: "file-1", name: "file.txt" }),
};

describe("tile keyboard utilities", () => {
  it("reads identifiers and names from both tile kinds", () => {
    expect(getTileId(folderTile)).toBe("folder-1");
    expect(getTileId(fileTile)).toBe("file-1");
    expect(getTileName(folderTile)).toBe("Folder");
    expect(getTileName(fileTile)).toBe("file.txt");
  });

  it("dispatches an operation to the matching tile handler", () => {
    const onFolder = vi.fn();
    const onFile = vi.fn();

    runTileOperation(folderTile, onFolder, onFile);
    runTileOperation(fileTile, onFolder, onFile);
    runTileOperation(undefined, onFolder, onFile);

    expect(onFolder).toHaveBeenCalledOnce();
    expect(onFolder).toHaveBeenCalledWith(folderTile);
    expect(onFile).toHaveBeenCalledOnce();
    expect(onFile).toHaveBeenCalledWith(fileTile);
  });
});
