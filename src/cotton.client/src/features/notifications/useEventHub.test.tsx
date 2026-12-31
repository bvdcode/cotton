import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { act, renderHook } from "@testing-library/react";
import type { ReactNode } from "react";
import { beforeEach, expect, it, vi } from "vitest";
import type { NotificationDto } from "@shared/api/notificationsApi";
import { queryKeys } from "@shared/api/queries/queryKeys";
import { useEventHub } from "./useEventHub";

const hub = vi.hoisted(() => ({
  receive: vi.fn<(notification: NotificationDto) => void>(),
  connect: vi.fn<() => void>(),
}));
vi.mock("../auth", () => ({ useAuth: () => ({ isAuthenticated: true }) }));
vi.mock("../../shared/signalr", () => ({
  HUB_METHODS: { NotificationReceived: "OnNotificationReceived" },
  eventHub: {
    start: vi.fn(),
    dispose: vi.fn(),
    onConnected: (handler: () => void) => {
      hub.connect.mockImplementation(handler);
      return vi.fn();
    },
    on: (_: string, handler: (notification: NotificationDto) => void) => {
      hub.receive.mockImplementation(handler);
      return vi.fn();
    },
  },
}));
vi.mock("../../shared/store/userPreferencesStore", () => ({
  selectNotificationSoundEnabled: vi.fn(),
  useUserPreferencesStore: () => false,
}));

const receivedKey = queryKeys.nodeSharing.received("user-1");
const createNotification = (titleKey: string): NotificationDto => ({
  id: "notification-1",
  createdAt: "2026-12-30T00:00:00Z",
  updatedAt: "2026-12-30T00:00:00Z",
  userId: "user-1",
  title: "Title",
  content: null,
  readAt: null,
  metadata: { "i18n.titleKey": titleKey, nodeId: "folder-1" },
});
let client: QueryClient;
const isStale = () => client.getQueryState(receivedKey)?.isInvalidated;

beforeEach(() => {
  client = new QueryClient();
  client.setQueryData(receivedKey, []);
  renderHook(() => useEventHub(), {
    wrapper: ({ children }: { children: ReactNode }) => (
      <QueryClientProvider client={client}>{children}</QueryClientProvider>
    ),
  });
});

it("refreshes the received folders when a folder is shared", () => {
  act(() =>
    hub.receive(createNotification("notifications:server.folderShared.title")),
  );
  expect(isStale()).toBe(true);
});

it("keeps the received folders on other notifications", () => {
  act(() =>
    hub.receive(
      createNotification("notifications:server.sharedLinkOpened.title"),
    ),
  );
  expect(isStale()).toBe(false);
});

it("refreshes the received folders after a reconnect", () => {
  act(() => hub.connect());
  expect(isStale()).toBe(true);
});
