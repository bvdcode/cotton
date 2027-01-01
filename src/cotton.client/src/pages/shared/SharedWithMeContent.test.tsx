import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { layoutsApi } from "@shared/api/layoutsApi";
import { SharedWithMeContent } from "./SharedWithMeContent";

const navigate = vi.fn();
const confirm = vi.fn().mockResolvedValue({ confirmed: true });
type AuthState = { user: { id: string } };
vi.mock("../../features/auth", () => ({
  useAuth: () => ({ user: { id: "user-1" } }),
}));
vi.mock("react-router-dom", () => ({ useNavigate: () => navigate }));
vi.mock("material-ui-confirm", () => ({ useConfirm: () => confirm }));
vi.mock("react-i18next", () => ({
  useTranslation: () => ({
    t: (key: string) => key,
    i18n: { resolvedLanguage: "en" },
  }),
}));
vi.mock("@shared/api/layoutsApi", () => ({
  layoutsApi: { listSharedWithMe: vi.fn(), removeNodeShare: vi.fn() },
}));
const places = vi.hoisted(() => ({
  mountSharedFolder: vi.fn().mockResolvedValue(undefined),
  unmountSharedFolder: vi.fn().mockResolvedValue(undefined),
}));
vi.mock("@shared/store/mountedFolders", () => places);
vi.mock("@shared/ui/FolderPickerDialog", () => ({
  FolderPickerDialog: (props: {
    onSelect: (folder: { id: string }) => void;
  }) => <button onClick={() => props.onSelect({ id: "target" })}>pick</button>,
}));
vi.mock("@shared/store/authStore", () => ({
  useAuthStore: (selector: (state: AuthState) => string) =>
    selector({ user: { id: "user-1" } }),
}));

const share = {
  id: "share-1",
  createdAt: "2026-01-01T00:00:00Z",
  updatedAt: "2026-01-01T00:00:00Z",
  nodeId: "folder-1",
  userId: "user-1",
  username: "recipient",
  permission: "Viewer" as const,
  nodeName: "Shared folder",
  ownerId: "owner",
  ownerUsername: "owner",
  nodeCreatedAt: "2025-05-01T00:00:00Z",
  nodeUpdatedAt: "2025-06-01T00:00:00Z",
  mountParentId: null,
  mountName: null,
};

const renderPage = () =>
  render(
    <QueryClientProvider client={new QueryClient()}>
      <SharedWithMeContent />
    </QueryClientProvider>,
  );

describe("SharedWithMeContent", () => {
  it("opens a received folder and removes it after leaving", async () => {
    vi.mocked(layoutsApi.listSharedWithMe).mockResolvedValue([share]);
    vi.mocked(layoutsApi.removeNodeShare).mockImplementation(async () => {
      vi.mocked(layoutsApi.listSharedWithMe).mockResolvedValue([]);
    });
    renderPage();
    await screen.findByText("Shared folder");
    fireEvent.click(screen.getByRole("button", { name: /^Shared folder/ }));
    expect(navigate).toHaveBeenCalledWith("/files/folder-1");
    fireEvent.click(
      screen.getByRole("button", { name: "sharedWithMe.leaveFor" }),
    );
    await waitFor(() =>
      expect(layoutsApi.removeNodeShare).toHaveBeenCalledWith(
        "folder-1",
        "user-1",
      ),
    );
    await waitFor(() =>
      expect(screen.queryByText("Shared folder")).not.toBeInTheDocument(),
    );
  });

  it("places a received folder into the chosen own folder", async () => {
    vi.mocked(layoutsApi.listSharedWithMe).mockResolvedValue([share]);
    renderPage();
    fireEvent.click(
      await screen.findByRole("button", { name: /^sharedWithMe.mount:/ }),
    );
    fireEvent.click(screen.getByText("pick"));
    await waitFor(() =>
      expect(places.mountSharedFolder).toHaveBeenCalledWith(
        "folder-1",
        "target",
      ),
    );
  });

  it("removes a placed folder and reports a failure", async () => {
    vi.mocked(layoutsApi.listSharedWithMe).mockResolvedValue([
      { ...share, mountParentId: "target", mountName: "Shared folder" },
    ]);
    places.unmountSharedFolder.mockRejectedValueOnce(new Error("offline"));
    renderPage();
    fireEvent.click(
      await screen.findByRole("button", { name: /^sharedWithMe.unmount:/ }),
    );
    await screen.findByText("sharedWithMe.mountError");
    expect(places.unmountSharedFolder).toHaveBeenCalledWith("folder-1");
  });
});
