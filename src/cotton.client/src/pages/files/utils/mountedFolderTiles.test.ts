import { expect, it } from "vitest";
import type { ReceivedNodeShareDto } from "@shared/api/layoutsApi";
import type { FileSystemTile } from "@shared/types/FileListViewTypes";
import { createFile, createFolder } from "../../../test/fileFixtures";
import {
  insertMountedFolders,
  matchesNameFilter,
  toMountedFolderTile,
} from "./mountedFolderTiles";

const share: ReceivedNodeShareDto = {
  id: "share",
  createdAt: "2026-01-01T00:00:00Z",
  updatedAt: "2026-01-01T00:00:00Z",
  nodeId: "shared",
  userId: "me",
  username: "me",
  permission: "Viewer",
  nodeName: "Photos",
  ownerId: "owner",
  ownerUsername: "alice",
  nodeCreatedAt: "2025-05-01T00:00:00Z",
  nodeUpdatedAt: "2025-06-01T00:00:00Z",
  mountParentId: "root",
  mountName: "Family",
};
const tiles: FileSystemTile[] = [
  { kind: "folder", node: createFolder({ id: "a", name: "Archive" }) },
  { kind: "folder", node: createFolder({ id: "w", name: "Work" }) },
  { kind: "file", file: createFile({ id: "f", name: "Alpha.txt" }) },
];
const names = (items: FileSystemTile[]) =>
  items.map((tile) =>
    tile.kind === "folder" ? tile.node.name : tile.file.name,
  );

it("uses the recipient's name and keeps the owner", () => {
  const tile = toMountedFolderTile(share);
  expect(tile.mountedFrom).toBe("alice");
  expect(tile.node).toMatchObject({
    id: "shared",
    name: "Family",
    parentId: "root",
    createdAt: share.nodeCreatedAt,
    updatedAt: share.nodeUpdatedAt,
  });
});

it("places mounted folders by name before files", () => {
  const mounted = [
    toMountedFolderTile(share),
    toMountedFolderTile({ ...share, nodeId: "z", mountName: "Zoo" }),
  ];
  expect(names(insertMountedFolders(tiles, mounted, {}))).toEqual([
    "Archive",
    "Family",
    "Work",
    "Zoo",
    "Alpha.txt",
  ]);
  const reversed = [tiles[1], tiles[0], tiles[2]];
  expect(
    names(
      insertMountedFolders(reversed, mounted, {
        sortBy: "Name",
        descending: true,
      }),
    ),
  ).toEqual(["Zoo", "Work", "Family", "Archive", "Alpha.txt"]);
});

it.each([
  ["Contains", "AMI", true],
  ["DoesNotContain", "ami", false],
  ["Equals", "family", true],
  ["DoesNotEqual", "family", false],
  ["StartsWith", "fam", true],
  ["EndsWith", "fam", false],
  ["IsEmpty", undefined, false],
  ["IsNotEmpty", undefined, true],
] as const)("filters by name with %s", (filterOperator, filterValue, match) => {
  expect(
    matchesNameFilter("Family", {
      filterBy: "Name",
      filterOperator,
      filterValue,
    }),
  ).toBe(match);
});

it("hides mounted folders when filtering by size", () => {
  expect(
    matchesNameFilter("Family", {
      filterBy: "SizeBytes",
      filterOperator: "GreaterThan",
      filterValue: "1",
    }),
  ).toBe(false);
});
