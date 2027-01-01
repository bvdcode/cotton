import { act, renderHook } from "@testing-library/react";
import { beforeEach, expect, it, vi } from "vitest";
import type { NodeDto, ReceivedNodeShareDto } from "@shared/api/layoutsApi";
import { FOLDER_ENCRYPTION_POLICY_KEY } from "@shared/crypto";
import { useFilesPageNavigation } from "./useFilesPageNavigation";

const navigate = vi.hoisted(() => vi.fn());
const access = vi.hoisted(() => ({
  isShared: true as boolean | undefined,
  sharedRoot: null as Pick<
    ReceivedNodeShareDto,
    "nodeId" | "mountParentId" | "mountName"
  > | null,
  canEdit: false,
}));
vi.mock("react-router-dom", () => ({ useNavigate: () => navigate }));
const mountParents = vi.hoisted(() => ({ get: vi.fn() }));
vi.mock("./useMountParents", () => ({ useMountParents: mountParents.get }));
vi.mock("./useSharedFolderAccess", () => ({
  useSharedFolderAccess: () => access,
}));

const node = (id: string, parentId: string | null): NodeDto => ({
  id,
  parentId,
  layoutId: "layout",
  name: id,
  metadata: {},
  createdAt: "2026-01-01T00:00:00Z",
  updatedAt: "2026-01-01T00:00:00Z",
});
const shared = node("shared", "owner-root");
const nested = node("nested", "shared");

const goUp = (current: NodeDto, ancestors: NodeDto[]) => {
  const { result } = renderHook(() =>
    useFilesPageNavigation(current.id, "root", current, ancestors, null),
  );
  act(() => result.current.handleGoUp());
  return result.current;
};

beforeEach(() => {
  navigate.mockClear();
  mountParents.get.mockReturnValue([]);
  access.isShared = true;
  access.sharedRoot = {
    nodeId: "shared",
    mountParentId: null,
    mountName: null,
  };
  access.canEdit = false;
});

it("makes a folder shared for editing writable but still received", () => {
  access.canEdit = true;
  const navigation = goUp(shared, []);
  expect(navigation.readOnly).toBe(false);
  expect(navigation.received).toBe(true);
});

it("keeps an encrypted folder of another person read-only for an editor", () => {
  access.canEdit = true;
  const encrypted = {
    ...shared,
    metadata: { [FOLDER_ENCRYPTION_POLICY_KEY]: "true" },
  };
  expect(goUp(encrypted, []).readOnly).toBe(true);
  expect(goUp(nested, [encrypted]).readOnly).toBe(true);
});

it("leads up from the shared folder to the received list", () => {
  const navigation = goUp(shared, []);
  expect(navigation.readOnly).toBe(true);
  expect(navigation.canGoUp).toBe(true);
  expect(navigate).toHaveBeenCalledWith("/shared?tab=shared-with-me");
});

it("leads up from a nested folder to its parent", () => {
  const navigation = goUp(nested, [shared]);
  expect(navigate).toHaveBeenCalledWith("/files/shared");
  expect(navigation.breadcrumbs.map((item) => item.id)).toEqual([
    "shared",
    "nested",
  ]);
});

it("keeps own folders writable and unknown ones read-only", () => {
  access.sharedRoot = null;
  access.isShared = false;
  expect(goUp(node("own", "root"), [node("root", null)]).readOnly).toBe(false);
  expect(navigate).toHaveBeenCalledWith("/files/root");
  expect(goUp(node("root", null), []).canGoUp).toBe(false);
  access.isShared = undefined;
  expect(goUp(node("own", null), []).readOnly).toBe(true);
});

it("shows a mounted folder under its own path", () => {
  access.sharedRoot = {
    nodeId: "shared",
    mountParentId: "mine",
    mountName: "Family photos",
  };
  mountParents.get.mockReturnValue([node("root", null), node("mine", "root")]);
  const navigation = goUp(shared, []);
  expect(mountParents.get).toHaveBeenCalledWith("mine");
  expect(navigate).toHaveBeenCalledWith("/files/mine");
  expect(navigation.breadcrumbs.map((item) => item.name)).toEqual([
    "root",
    "mine",
    "Family photos",
  ]);
  expect(goUp(nested, [shared]).breadcrumbs.at(-1)?.name).toBe("nested");
  expect(navigate).toHaveBeenLastCalledWith("/files/shared");
});
