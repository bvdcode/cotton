import { afterEach, beforeEach, expect, it, vi } from "vitest";
import type { NodeDto } from "../api/layoutsApi";
import { nodesApi } from "../api/nodesApi";
import { queryClient } from "../api/queries/queryClient";
import { queryKeys } from "../api/queries/queryKeys";
import { FOLDER_ENCRYPTION_POLICY_KEY } from "../crypto";
import { getMoveTarget } from "./moveState";

const folder = (id: string, metadata: Record<string, string>): NodeDto => ({
  id,
  parentId: null,
  layoutId: "layout",
  name: id,
  metadata,
  createdAt: "2026-01-01T00:00:00Z",
  updatedAt: "2026-01-01T00:00:00Z",
});
const encrypted = { [FOLDER_ENCRYPTION_POLICY_KEY]: "true" };

beforeEach(() => {
  queryClient.setQueryData(queryKeys.nodeSharing.received(""), [
    { id: "share", nodeId: "shared" },
  ]);
});

afterEach(() => {
  vi.restoreAllMocks();
  queryClient.clear();
});

const target = (node: NodeDto, ancestors: NodeDto[]) => {
  vi.spyOn(nodesApi, "getNode").mockResolvedValue(node);
  vi.spyOn(nodesApi, "getAncestors").mockResolvedValue(ancestors);
  return getMoveTarget(node.id);
};

it("rejects an encrypted folder of another person", async () => {
  await expect(
    target(folder("nested", encrypted), [folder("shared", {})]),
  ).rejects.toThrow();
});

it("accepts own encrypted folders and plain folders of another person", async () => {
  await expect(target(folder("own", encrypted), [])).resolves.toMatchObject({
    encryptsNewFiles: true,
  });
  await expect(target(folder("shared", {}), [])).resolves.toMatchObject({
    encryptsNewFiles: false,
  });
});
