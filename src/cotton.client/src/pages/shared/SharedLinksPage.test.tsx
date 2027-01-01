import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { expect, it, vi } from "vitest";
import { sharedLinksApi, type SharedLink } from "@shared/api/sharedLinksApi";
import { SharedLinksPage } from "./SharedLinksPage";

vi.mock("../../features/auth", () => ({
  useAuth: () => ({ user: { id: "owner" } }),
}));

vi.mock("material-ui-confirm", () => ({
  useConfirm: () => vi.fn(),
}));

vi.mock("react-i18next", () => ({
  useTranslation: () => ({
    t: (key: string) => key,
    i18n: { resolvedLanguage: "en" },
  }),
}));

vi.mock("@shared/api/sharedLinksApi", () => ({
  sharedLinksApi: { list: vi.fn(), revoke: vi.fn() },
}));

it("keeps a revoked link in history when the browser clock lags behind the server", async () => {
  const serverTime = Date.now() + 60 * 60 * 1_000;
  const expiredAt = new Date(serverTime - 1_000).toISOString();
  const revoked: SharedLink = {
    id: "revoked",
    kind: "Folder",
    targetId: "folder",
    allowUpload: false,
    hideFolderContent: false,
    deleteAfterUse: false,
    name: "Revoked link",
    sharedName: "Revoked link",
    token: "revoked",
    createdAt: expiredAt,
    updatedAt: expiredAt,
    expiresAt: expiredAt,
    metadata: {},
  };
  vi.mocked(sharedLinksApi.list).mockImplementation(async (includeExpired) => ({
    links: includeExpired ? [revoked] : [],
    serverTime,
    receivedAt: performance.now(),
  }));
  const queryClient = new QueryClient();

  render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter>
        <SharedLinksPage />
      </MemoryRouter>
    </QueryClientProvider>,
  );

  fireEvent.click(await screen.findByRole("button", { name: "showExpired" }));
  expect(await screen.findByText("Revoked link")).toBeInTheDocument();
  expect(screen.getByText("expiredAgo")).toBeInTheDocument();
  expect(screen.queryByRole("link")).not.toBeInTheDocument();
  expect(
    screen.queryByRole("button", { name: "revoke" }),
  ).not.toBeInTheDocument();
});
