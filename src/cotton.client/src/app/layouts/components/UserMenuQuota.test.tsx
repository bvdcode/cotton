import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter } from "react-router-dom";
import { afterEach, expect, it, vi } from "vitest";
import { invalidateLayoutOverview } from "../../../shared/api/queries/layouts";
import { storageQuotaApi } from "../../../shared/api/storageQuotaApi";
import { UserMenu } from "./UserMenu";

vi.mock("react-i18next", async (importOriginal) => ({
  ...(await importOriginal<typeof import("react-i18next")>()),
  useTranslation: () => ({
    t: (key: string, options?: { used?: string }) => options?.used ?? key,
  }),
}));
vi.mock("../../../features/auth", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../../../features/auth")>()),
  useAuth: () => ({
    user: { id: "user-1", username: "user" },
    logout: vi.fn(),
  }),
}));
vi.mock("../../../shared/store/useServerSettings", () => ({
  useServerSettings: () => ({ data: undefined }),
}));

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

it("reads the quota when the menu is opened after files have changed", async () => {
  const usage = (usedBytes: number) => ({
    usedBytes,
    quotaBytes: null,
    availableBytes: null,
  });
  const getCurrent = vi
    .spyOn(storageQuotaApi, "getCurrent")
    .mockResolvedValueOnce(usage(1024))
    .mockResolvedValueOnce(usage(0));
  const client = new QueryClient();
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter>
        <UserMenu />
      </MemoryRouter>
    </QueryClientProvider>,
  );
  expect(getCurrent).not.toHaveBeenCalled();

  fireEvent.click(screen.getByRole("button"));
  await screen.findByText("1.00 KB");
  fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });
  await waitFor(() => expect(screen.queryByText("1.00 KB")).toBeNull());
  await invalidateLayoutOverview(client);
  expect(getCurrent).toHaveBeenCalledOnce();

  fireEvent.click(screen.getByRole("button"));
  await screen.findByText("0 B");
  client.clear();
});
