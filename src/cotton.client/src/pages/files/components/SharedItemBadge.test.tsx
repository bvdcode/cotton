import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { beforeEach, expect, it, vi } from "vitest";
import { layoutsApi, type NodeUserShareDto } from "@shared/api/layoutsApi";
import { sharedLinksApi, type SharedLink } from "@shared/api/sharedLinksApi";
import { SharedItemBadge } from "./SharedItemBadge";

type AuthState = { user: { id: string } };
vi.mock("@shared/store/authStore", () => ({
  useAuthStore: (selector: (state: AuthState) => string) =>
    selector({ user: { id: "owner" } }),
}));
vi.mock("react-i18next", () => ({
  useTranslation: () => ({
    t: (key: string) => key,
    i18n: { resolvedLanguage: "en" },
  }),
}));
vi.mock("@shared/api/layoutsApi", () => ({
  layoutsApi: { listGrantedShares: vi.fn() },
}));
vi.mock("@shared/api/sharedLinksApi", () => ({
  sharedLinksApi: { list: vi.fn() },
}));

const timestamp = "2026-12-30T00:00:00Z";
const link: SharedLink = {
  id: "link-1",
  kind: "Folder",
  targetId: "folder-1",
  token: "holiday",
  name: "Holiday",
  sharedName: "Holiday",
  createdAt: timestamp,
  updatedAt: timestamp,
  expiresAt: null,
  allowUpload: false,
  hideFolderContent: false,
  deleteAfterUse: false,
  metadata: {},
};
const person: NodeUserShareDto = {
  id: "share-1",
  createdAt: timestamp,
  updatedAt: timestamp,
  nodeId: "folder-1",
  userId: "boris-id",
  username: "boris",
  permission: "Viewer",
  nodeName: "Holiday",
  ownerId: "owner",
  ownerUsername: "anna",
};
const onCardClick = vi.fn();
const onCardKeyDown = vi.fn();

const renderBadge = (links: SharedLink[], people: NodeUserShareDto[]) => {
  vi.mocked(sharedLinksApi.list).mockResolvedValue({
    links,
    serverTime: Date.parse(timestamp),
    receivedAt: performance.now(),
  });
  vi.mocked(layoutsApi.listGrantedShares).mockResolvedValue(people);
  render(
    <QueryClientProvider client={new QueryClient()}>
      <div onClick={onCardClick} onKeyDown={onCardKeyDown}>
        <SharedItemBadge itemId="folder-1" name="Holiday" />
      </div>
    </QueryClientProvider>,
  );
};
const findBadge = () => screen.findByRole("button", { name: "access.label" });

beforeEach(() => {
  vi.clearAllMocks();
});

it("stays hidden for items that are not shared", async () => {
  renderBadge(
    [{ ...link, targetId: "folder-2" }],
    [{ ...person, nodeId: "folder-2" }],
  );

  await waitFor(() =>
    expect(layoutsApi.listGrantedShares).toHaveBeenCalledOnce(),
  );
  expect(screen.queryByRole("button")).not.toBeInTheDocument();
});

it("lists the links and people without opening the card", async () => {
  renderBadge([link], [person]);
  const badge = await findBadge();
  fireEvent.keyDown(badge, { key: "Enter" });
  fireEvent.click(badge);

  expect(await screen.findByRole("dialog")).toBeInTheDocument();
  expect(screen.getByRole("link", { name: "/s/holiday" })).toBeInTheDocument();
  expect(screen.getByText("access.view · neverExpires")).toBeInTheDocument();
  expect(await screen.findByText("boris")).toBeInTheDocument();
  expect(onCardClick).not.toHaveBeenCalled();
  expect(onCardKeyDown).not.toHaveBeenCalled();
});

it.each([
  [{ allowUpload: true }, "access.viewAndUpload · neverExpires"],
  [
    { allowUpload: true, hideFolderContent: true },
    "access.upload · neverExpires",
  ],
  [{ deleteAfterUse: true }, "access.view · access.oneTime · neverExpires"],
  [{ expiresAt: "2027-01-06T00:00:00Z" }, "access.view · expiresIn"],
])("describes the rights of a link with %o", async (settings, description) => {
  renderBadge([{ ...link, ...settings }], []);
  fireEvent.click(await findBadge());

  expect(await screen.findByText(description)).toBeInTheDocument();
});
