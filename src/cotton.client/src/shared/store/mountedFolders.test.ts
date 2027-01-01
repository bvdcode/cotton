import { beforeEach, expect, it, vi } from "vitest";
import { layoutsApi, type ReceivedNodeShareDto } from "../api/layoutsApi";
import { queryClient } from "../api/queries/queryClient";
import { queryKeys } from "../api/queries/queryKeys";
import { moveCandidatesToTarget } from "../hooks/fileTransferExecution";
import {
  isMountedIn,
  mountSharedFolder,
  unmountSharedFolder,
} from "./mountedFolders";

const api = vi.hoisted(() => ({
  mountSharedNode: vi.fn(),
  unmountSharedNode: vi.fn(),
  moveNode: vi.fn(),
}));
vi.mock("../api/layoutsApi", () => ({ layoutsApi: api }));
vi.mock("./authStore", () => ({
  useAuthStore: { getState: () => ({ user: { id: "me" } }) },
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
  mountName: "Photos",
};
const key = queryKeys.nodeSharing.received("me");

beforeEach(() => {
  vi.clearAllMocks();
  queryClient.setQueryData<ReceivedNodeShareDto[]>(key, [share]);
  api.mountSharedNode.mockImplementation(
    async (nodeId: string, mountParentId: string, name?: string) => ({
      ...share,
      nodeId,
      mountParentId,
      mountName: name ?? share.mountName,
    }),
  );
  api.unmountSharedNode.mockResolvedValue(undefined);
});

it("keeps the cached list in step with the server", async () => {
  await mountSharedFolder("shared", "target", "Family");
  expect(layoutsApi.mountSharedNode).toHaveBeenCalledWith(
    "shared",
    "target",
    "Family",
  );
  expect(isMountedIn("shared", "root")).toBe(false);
  expect(isMountedIn("shared", "target")).toBe(true);
  await unmountSharedFolder("shared");
  expect(isMountedIn("shared", "target")).toBe(false);
  expect(queryClient.getQueryData<ReceivedNodeShareDto[]>(key)).toHaveLength(1);
});

it("moves a mounted folder by changing only its place", async () => {
  const item = {
    id: "shared",
    kind: "folder",
    sourceParentId: "root",
  } as const;
  const result = await moveCandidatesToTarget({
    operation: "move",
    candidates: [item],
    confirmConflict: vi.fn(),
    targetEncryptsNewFiles: true,
    targetParentId: "target",
  });
  expect(result.succeeded).toEqual([item]);
  expect(result.movedFoldersToEncrypt).toEqual([]);
  expect([...result.sourceParents]).toEqual(["root"]);
  expect(api.mountSharedNode).toHaveBeenCalledWith(
    "shared",
    "target",
    undefined,
  );
  expect(api.moveNode).not.toHaveBeenCalled();
});

it("leaves the place unchanged when the server refuses", async () => {
  api.mountSharedNode.mockRejectedValue(new Error("refused"));
  await expect(mountSharedFolder("shared", "target")).rejects.toThrow();
  expect(isMountedIn("shared", "root")).toBe(true);
});
