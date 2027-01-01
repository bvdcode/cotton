import { renderHook } from "@testing-library/react";
import type { GridFilterModel } from "@mui/x-data-grid";
import { beforeEach, expect, it, vi } from "vitest";
import type { ReceivedNodeShareDto } from "@shared/api/layoutsApi";
import type {
  FileSystemTile,
  PaginationProps,
} from "@shared/types/FileListViewTypes";
import { createFolder } from "../../../test/fileFixtures";
import { useMountedFolderTiles } from "./useMountedFolderTiles";

const received = vi.hoisted(() => ({ data: [] as ReceivedNodeShareDto[] }));
vi.mock("@shared/api/queries/nodeSharing", () => ({
  useReceivedNodeSharesQuery: () => received,
}));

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
  { kind: "folder", node: createFolder({ id: "own", name: "Own" }) },
];
const serverPage = (
  page: number,
  totalCount: number,
  filterModel: GridFilterModel = { items: [] },
): PaginationProps => ({
  mode: "server",
  model: { page, pageSize: 100 },
  totalCount,
  onPaginationModelChange: vi.fn(),
  query: {
    namesEnabled: true,
    sortModel: [],
    filterModel,
    onSortModelChange: vi.fn(),
    onFilterModelChange: vi.fn(),
  },
});
const view = (
  pagination: PaginationProps | undefined,
  nodeId = "root",
  ready = true,
) => {
  const { result } = renderHook(() =>
    useMountedFolderTiles({ nodeId, ready, tiles, pagination }),
  );
  return {
    ids: result.current.tiles.map((tile) =>
      tile.kind === "folder" ? tile.node.id : tile.file.id,
    ),
    total: result.current.pagination?.totalCount,
    count: result.current.mountedCount,
  };
};

beforeEach(() => {
  received.data = [share];
});

it("adds mounted folders only to the folder that holds them", () => {
  expect(view(undefined)).toEqual({
    ids: ["shared", "own"],
    total: undefined,
    count: 1,
  });
  expect(view(undefined, "other").ids).toEqual(["own"]);
  expect(view(undefined, "root", false).ids).toEqual(["own"]);
});

it("shows mounted folders on the first page only", () => {
  expect(view(serverPage(0, 1))).toMatchObject({
    ids: ["shared", "own"],
    total: 2,
  });
  expect(view(serverPage(0, 250))).toMatchObject({
    ids: ["shared", "own"],
    total: 250,
  });
  expect(view(serverPage(1, 250)).ids).toEqual(["own"]);
});

it("applies the name filter to mounted folders", () => {
  const filter = (value: string): GridFilterModel => ({
    items: [{ field: "name", operator: "contains", value }],
  });
  expect(view(serverPage(0, 1, filter("fam"))).ids).toEqual(["shared", "own"]);
  expect(view(serverPage(0, 1, filter("own")))).toMatchObject({
    ids: ["own"],
    total: 1,
  });
});
