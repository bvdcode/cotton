import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { beforeEach, expect, it, vi } from "vitest";
import type { NotificationDto } from "@shared/api/notificationsApi";
import { NotificationListItem } from "./NotificationListItem";

const navigate = vi.fn();
const confirm = vi.fn().mockResolvedValue({ confirmed: true });
vi.mock("react-router-dom", () => ({ useNavigate: () => navigate }));
vi.mock("material-ui-confirm", () => ({ useConfirm: () => confirm }));
vi.mock("react-i18next", () => ({
  initReactI18next: { type: "3rdParty", init: vi.fn() },
  useTranslation: () => ({ t: (key: string) => key }),
}));

const notification: NotificationDto = {
  id: "notification-1",
  createdAt: "2026-12-30T00:00:00Z",
  updatedAt: "2026-12-30T00:00:00Z",
  userId: "user-1",
  title: "Folder shared with you",
  content: "anna shared the folder 'Photos' with you.",
  readAt: null,
  metadata: {
    "i18n.titleKey": "notifications:server.folderShared.title",
    nodeId: "folder-1",
  },
};
const onRead = vi.fn();
const onNavigate = vi.fn();

const click = (item: NotificationDto) => {
  render(
    <NotificationListItem
      notification={item}
      onRead={onRead}
      onNavigate={onNavigate}
    />,
  );
  fireEvent.click(screen.getByRole("button"));
};

beforeEach(() => {
  vi.clearAllMocks();
});

it("opens the shared folder and marks the notification as read", () => {
  click(notification);

  expect(navigate).toHaveBeenCalledExactlyOnceWith("/files/folder-1");
  expect(onNavigate).toHaveBeenCalledOnce();
  expect(onRead).toHaveBeenCalledExactlyOnceWith("notification-1");
  expect(confirm).not.toHaveBeenCalled();
});

it("shows the details of other notifications even if they mention a folder", async () => {
  click({
    ...notification,
    metadata: {
      "i18n.titleKey": "notifications:server.sharedLinkOpened.title",
      nodeId: "folder-1",
    },
  });

  await waitFor(() => expect(onRead).toHaveBeenCalledOnce());
  expect(confirm).toHaveBeenCalledOnce();
  expect(navigate).not.toHaveBeenCalled();
  expect(onNavigate).not.toHaveBeenCalled();
});

it("does not mark a read notification again", () => {
  click({ ...notification, readAt: "2026-12-30T01:00:00Z" });

  expect(navigate).toHaveBeenCalledOnce();
  expect(onRead).not.toHaveBeenCalled();
});
