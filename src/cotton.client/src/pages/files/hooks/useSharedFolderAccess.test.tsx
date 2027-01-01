import { renderHook } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { NodeDto, ReceivedNodeShareDto } from "@shared/api/layoutsApi";
import { useSharedFolderAccess } from "./useSharedFolderAccess";

const share: ReceivedNodeShareDto = {
  id: "share-1",
  createdAt: "2026-01-01T00:00:00Z",
  updatedAt: "2026-01-01T00:00:00Z",
  nodeId: "shared",
  userId: "user-1",
  username: "recipient",
  permission: "Viewer",
  nodeName: "Shared",
  ownerId: "owner",
  ownerUsername: "owner",
  nodeCreatedAt: "2025-05-01T00:00:00Z",
  nodeUpdatedAt: "2025-06-01T00:00:00Z",
  mountParentId: null,
  mountName: null,
};

interface ReceivedState {
  isPending: boolean;
  isError: boolean;
  data: ReceivedNodeShareDto[] | undefined;
}

const received = vi.hoisted(() => ({
  current: { isPending: false, isError: false, data: [] } as ReceivedState,
  refetch: vi.fn(),
}));

vi.mock("@shared/api/queries/nodeSharing", () => ({
  useReceivedNodeSharesQuery: () => ({
    ...received.current,
    refetch: received.refetch,
  }),
}));

const loaded: ReceivedState = {
  isPending: false,
  isError: false,
  data: [share],
};
const pending: ReceivedState = {
  isPending: true,
  isError: false,
  data: undefined,
};
const failed: ReceivedState = {
  isPending: false,
  isError: true,
  data: undefined,
};

const node = (id: string, parentId: string | null): NodeDto => ({
  id,
  parentId,
  layoutId: "layout",
  name: id,
  metadata: {},
  createdAt: "2026-01-01T00:00:00Z",
  updatedAt: "2026-01-01T00:00:00Z",
});
const ownRoot = node("root", null);
const own = node("own", "root");
const shared = node("shared", "owner-root");
const nested = node("nested", "shared");

const renderAccess = (
  nodeId: string,
  currentNode: NodeDto | null,
  ancestors: NodeDto[],
  error: string | null = null,
) =>
  renderHook(() =>
    useSharedFolderAccess(nodeId, ownRoot.id, currentNode, ancestors, error),
  ).result.current;

describe("useSharedFolderAccess", () => {
  beforeEach(() => {
    received.current = loaded;
    received.refetch.mockClear();
  });

  it.each([
    ["loading", pending],
    ["failed", failed],
    ["loaded", loaded],
  ])("knows own folders when the received list is %s", (_, state) => {
    received.current = state;
    expect(renderAccess("root", ownRoot, []).isShared).toBe(false);
    expect(renderAccess("own", own, [ownRoot]).isShared).toBe(false);
  });

  it("recognizes a received folder and its descendants", () => {
    expect(renderAccess("shared", shared, []).isShared).toBe(true);
    const access = renderAccess("nested", nested, [shared]);
    expect(access.isShared).toBe(true);
    expect(access.sharedRoot?.nodeId).toBe("shared");
  });

  it("allows editing only inside a folder shared for editing", () => {
    const editable: ReceivedNodeShareDto = {
      ...share,
      id: "share-2",
      nodeId: "nested",
      permission: "Editor",
    };
    received.current = { ...loaded, data: [share, editable] };
    expect(renderAccess("shared", shared, []).canEdit).toBe(false);
    expect(renderAccess("nested", nested, [shared]).canEdit).toBe(true);
    expect(
      renderAccess("deep", node("deep", "nested"), [shared, nested]).canEdit,
    ).toBe(true);
    expect(renderAccess("nested", null, []).canEdit).toBe(true);
  });

  it("keeps the wider right when a nested folder is shared for viewing", () => {
    received.current = {
      ...loaded,
      data: [
        { ...share, permission: "Editor" },
        { ...share, id: "share-2", nodeId: "nested" },
      ],
    };
    expect(renderAccess("nested", nested, [shared]).canEdit).toBe(true);
  });

  it.each([
    ["loading", pending],
    ["failed", failed],
  ])("does not decide about other folders while the list is %s", (_, state) => {
    received.current = state;
    expect(renderAccess("shared", shared, []).isShared).toBeUndefined();
  });

  it("treats a folder outside the received list as own", () => {
    expect(renderAccess("other", node("other", null), []).isShared).toBe(false);
  });

  it("stays undecided for a failed folder that left the received list", () => {
    received.current = { ...loaded, data: [] };
    expect(
      renderAccess("nested", nested, [shared], "not found").isShared,
    ).toBeUndefined();
    expect(renderAccess("own", own, [ownRoot], "offline").isShared).toBe(false);
  });

  it("does not decide while the previous folder is still displayed", () => {
    expect(renderAccess("other", shared, []).isShared).toBeUndefined();
    expect(renderAccess("shared", node("other", null), []).isShared).toBe(true);
  });

  it("refreshes the received list when a shared folder stops loading", () => {
    renderAccess("shared", shared, []);
    expect(received.refetch).not.toHaveBeenCalled();
    renderAccess("shared", shared, [], "not found");
    expect(received.refetch).toHaveBeenCalledOnce();
  });
});
