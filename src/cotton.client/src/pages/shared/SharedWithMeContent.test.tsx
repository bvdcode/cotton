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
    fireEvent.click(screen.getByRole("button", { name: /Shared folder/ }));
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
});
