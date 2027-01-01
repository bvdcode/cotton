import { act, cleanup, renderHook, waitFor } from "@testing-library/react";
import {
  QueryClient,
  QueryClientProvider,
  useQuery,
  type QueryKey,
} from "@tanstack/react-query";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createFile, createFolder } from "../../../test/fileFixtures";
import { HUB_METHODS } from "../../signalr/hubMethods";
import type { JsonValue } from "../../types/json";
import type { NodeResponse } from "../nodesApi";
import { clearFolderListingRefresh } from "./folderRefresh";
import type { NodeNavigation } from "./nodeNavigation";
import { queryKeys } from "./queryKeys";
import { useFileTreeCacheSync } from "./useFileTreeCacheSync";

type EventCallback = (...args: JsonValue[]) => void;

const hub = vi.hoisted(() => {
  const listeners = new Map<string, Set<EventCallback>>();
  const connected = new Set<(isReconnect: boolean) => void>();
  return {
    listeners,
    connected,
    start: vi.fn(async (): Promise<void> => undefined),
    onConnected: vi.fn((callback: (isReconnect: boolean) => void) => {
      connected.add(callback);
      return () => connected.delete(callback);
    }),
    on: vi.fn((method: string, callback: EventCallback): (() => void) => {
      const callbacks = listeners.get(method) ?? new Set<EventCallback>();
      callbacks.add(callback);
      listeners.set(method, callbacks);
      return () => callbacks.delete(callback);
    }),
    emit(method: string, ...args: JsonValue[]): void {
      for (const callback of listeners.get(method) ?? []) {
        callback(...args);
      }
    },
  };
});

vi.mock("../../signalr/eventHub", () => ({ eventHub: hub }));

const folderId = "11111111-1111-4111-8111-111111111111";
const otherFolderId = "22222222-2222-4222-8222-222222222222";
const childId = "33333333-3333-4333-8333-333333333333";

const file = createFile({ nodeId: folderId, previewHashEncryptedHex: null });
const listingKey = queryKeys.nodeChildren.overview(folderId, "user-1", 25_000);
const otherListingKey = queryKeys.nodeChildren.tiles(otherFolderId, "user-1");
const statsKey = queryKeys.layouts.stats("layout-1");
const recentKey = queryKeys.layouts.recentFiltered(
  "layout-1",
  12,
  [],
  [],
  true,
);
const imagesKey = queryKeys.layouts.recentFiltered(
  "layout-1",
  6,
  ["image/"],
  [],
  true,
);
const listing: NodeResponse = {
  content: {
    node: createFolder({ id: folderId }),
    ...createFolder({ id: folderId }),
    nodes: [],
    files: [file],
  },
  totalCount: 1,
};

let client: QueryClient;

const wrapper = ({ children }: { children: ReactNode }) => (
  <QueryClientProvider client={client}>{children}</QueryClientProvider>
);

const isInvalidated = (queryKey: QueryKey) =>
  client.getQueryState(queryKey)?.isInvalidated;

const activeListeners = () =>
  [...hub.listeners.values()].reduce((count, set) => count + set.size, 0) +
  hub.connected.size;

beforeEach(() => {
  client = new QueryClient({
    defaultOptions: { queries: { retry: false, gcTime: Infinity } },
  });
  client.setQueryData(listingKey, listing);
  client.setQueryData(otherListingKey, { pages: [], pageParams: [] });
  client.setQueryData(statsKey, { fileCount: 1 });
  client.setQueryData(recentKey, [file, { ...file, id: "file-2" }]);
  client.setQueryData(imagesKey, [file]);
});

afterEach(() => {
  cleanup();
  clearFolderListingRefresh(client);
  client.clear();
  hub.listeners.clear();
  hub.connected.clear();
  vi.clearAllMocks();
  vi.useRealTimers();
});

describe("cached folders and overview", () => {
  it("marks only the changed folder stale, and the overview with it", async () => {
    vi.useFakeTimers();
    renderHook(() => useFileTreeCacheSync(true), { wrapper });
    await act(async () => {
      hub.emit(HUB_METHODS.FileDeleted, {
        nodeFileId: file.id,
        parentNodeId: folderId,
      });
    });
    expect(isInvalidated(listingKey)).toBe(true);
    expect(isInvalidated(otherListingKey)).toBe(false);
    await act(async () => {
      await vi.advanceTimersByTimeAsync(250);
    });
    expect(isInvalidated(statsKey)).toBe(true);
    expect(isInvalidated(recentKey)).toBe(true);
  });

  it("marks every folder stale after the connection was lost", async () => {
    renderHook(() => useFileTreeCacheSync(true), { wrapper });
    const connect = (isReconnect: boolean) => {
      for (const callback of hub.connected) {
        callback(isReconnect);
      }
    };
    await act(async () => connect(false));
    expect(isInvalidated(listingKey)).toBe(false);
    await act(async () => connect(true));
    expect(isInvalidated(listingKey)).toBe(true);
    expect(isInvalidated(otherListingKey)).toBe(true);
  });

  it("reloads received folders when a place of one changes", () => {
    const receivedKey = queryKeys.nodeSharing.received("user-1");
    client.setQueryData(receivedKey, []);
    renderHook(() => useFileTreeCacheSync(true), { wrapper });
    act(() => hub.emit(HUB_METHODS.NodeRenamed, { id: folderId }));
    expect(isInvalidated(receivedKey)).toBe(false);
    act(() =>
      hub.emit(HUB_METHODS.FolderContentsChanged, { nodeIds: [folderId] }),
    );
    expect(isInvalidated(receivedKey)).toBe(true);
  });

  it.each([
    [HUB_METHODS.NodeRenamed, { id: folderId, name: "Renamed" }],
    [HUB_METHODS.NodeMetadataUpdated, { id: folderId }],
    [
      HUB_METHODS.NodeMoved,
      {
        node: { id: folderId },
        oldParentId: "root",
        newParentId: otherFolderId,
      },
    ],
  ])(
    "reloads the paths that lead through a folder on %s",
    (method, payload) => {
      const childKey = queryKeys.nodeNavigation.view(childId, "user-1");
      const otherKey = queryKeys.nodeNavigation.view(otherFolderId, "user-1");
      client.setQueryData<NodeNavigation>(childKey, {
        node: createFolder({ id: childId }),
        ancestors: [createFolder({ id: folderId })],
      });
      client.setQueryData<NodeNavigation>(otherKey, {
        node: createFolder({ id: otherFolderId }),
        ancestors: [],
      });
      renderHook(() => useFileTreeCacheSync(true), { wrapper });
      act(() => hub.emit(method, payload));
      expect(isInvalidated(childKey)).toBe(true);
      expect(isInvalidated(otherKey)).toBe(false);
    },
  );
});

describe("generated previews", () => {
  it("patches folders and recent files without reloading them", async () => {
    const fetchFiles = vi.fn(async () => [file]);
    const { result } = renderHook(
      () => {
        useFileTreeCacheSync(true);
        return useQuery({
          queryKey: recentKey,
          queryFn: fetchFiles,
          staleTime: Infinity,
        });
      },
      { wrapper },
    );
    act(() =>
      hub.emit(HUB_METHODS.PreviewGenerated, folderId, file.id, "abcd"),
    );
    await waitFor(() =>
      expect(result.current.data?.[0].previewHashEncryptedHex).toBe("abcd"),
    );
    expect(result.current.data?.[1].previewHashEncryptedHex).toBeNull();
    expect(client.getQueryData(imagesKey)).toEqual([
      { ...file, previewHashEncryptedHex: "abcd" },
    ]);
    expect(
      client.getQueryData<NodeResponse>(listingKey)?.content.files[0]
        .previewHashEncryptedHex,
    ).toBe("abcd");
    expect(fetchFiles).not.toHaveBeenCalled();
    expect(isInvalidated(listingKey)).toBe(false);
  });

  it("ignores malformed events and files that are not cached", async () => {
    vi.useFakeTimers();
    renderHook(() => useFileTreeCacheSync(true), { wrapper });
    const cached = client.getQueryCache().getAll().length;
    await act(async () => {
      hub.emit(HUB_METHODS.PreviewGenerated, folderId, file.id, null);
      hub.emit(HUB_METHODS.PreviewGenerated, { nodeId: folderId });
      hub.emit(HUB_METHODS.PreviewGenerated, "uncached", file.id, "abcd");
      hub.emit(HUB_METHODS.PreviewGenerated, folderId, "missing", "abcd");
      await vi.advanceTimersByTimeAsync(250);
    });
    expect(client.getQueryData(imagesKey)).toEqual([file]);
    expect(client.getQueryData(listingKey)).toEqual(listing);
    expect(client.getQueryCache().getAll()).toHaveLength(cached);
  });
});

it("listens only while the user is signed in", () => {
  const { rerender, unmount } = renderHook(
    ({ enabled }) => useFileTreeCacheSync(enabled),
    { wrapper, initialProps: { enabled: false } },
  );
  expect(activeListeners()).toBe(0);
  rerender({ enabled: true });
  expect(activeListeners()).toBeGreaterThan(0);
  rerender({ enabled: false });
  expect(activeListeners()).toBe(0);
  rerender({ enabled: true });
  unmount();
  expect(activeListeners()).toBe(0);
});
