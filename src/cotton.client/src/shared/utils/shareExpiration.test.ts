import { beforeEach, afterEach, expect, it, vi } from "vitest";
import i18n from "../../i18n";
import { filesApi } from "../api/filesApi";
import { layoutsApi } from "../api/layoutsApi";
import { httpClient } from "../api/httpClient";
import {
  userPreferencesApi,
  type UserPreferences,
} from "../api/userPreferencesApi";
import {
  useUserPreferencesStore,
  selectShareLinkExpireAfterMinutes,
} from "../store/userPreferencesStore";
import { toast } from "../ui/notifications";
import { shareQuickly } from "./shareQuickly";
import { copyShareLink, openSystemShare } from "./shareLinkAction";

vi.mock("@shared/api/sharedLinksApi", () => ({
  sharedLinksApi: {
    list: async () => ({ links: [], serverTime: 0, receivedAt: 0 }),
  },
}));
vi.mock("./shareLinkAction", () => ({
  copyShareLink: vi.fn(),
  openSystemShare: vi.fn(),
}));

const file = { kind: "file", id: "file", name: "test.txt" } as const;
const folder = { kind: "folder", id: "folder", name: "Folder" } as const;

beforeEach(async () => {
  await i18n.changeLanguage("en");
  useUserPreferencesStore.getState().reset();
});
afterEach(() => vi.restoreAllMocks());

it("distinguishes an unset default from explicitly unlimited expiration", () => {
  expect(
    selectShareLinkExpireAfterMinutes(useUserPreferencesStore.getState()),
  ).toBe(43200);
  useUserPreferencesStore
    .getState()
    .hydrateFromRemote({ shareLinkExpireAfterMinutes: "null" });
  expect(
    selectShareLinkExpireAfterMinutes(useUserPreferencesStore.getState()),
  ).toBeNull();
});

it("serializes unlimited file and folder links as explicit empty nullable query values", async () => {
  const get = vi
    .spyOn(httpClient, "get")
    .mockResolvedValue({ data: "/s/token" });
  await filesApi.getShareLink("file", null);
  await layoutsApi.getNodeShareLink("folder", null);
  for (const [url, options] of get.mock.calls) {
    expect(httpClient.getUri({ ...options, url })).toContain(
      "expireAfterMinutes=",
    );
    expect(options?.params).toMatchObject({ expireAfterMinutes: "" });
  }
  expect(get).toHaveBeenCalledTimes(2);
});

it.each([43200, null])(
  "shows the actual expiration once across file and folder shares (%s)",
  async (minutes) => {
    let saved: UserPreferences = {
      shareLinkExpireAfterMinutes: String(minutes),
    };
    useUserPreferencesStore.getState().hydrateFromRemote(saved);
    vi.spyOn(userPreferencesApi, "update").mockImplementation(async (patch) => {
      saved = { ...saved, ...patch };
      return saved;
    });
    vi.spyOn(filesApi, "getShareLink").mockResolvedValue("/s/file-token");
    vi.spyOn(layoutsApi, "getNodeShareLink").mockResolvedValue(
      "/s/folder-token",
    );
    vi.spyOn(toast, "success").mockReturnValue("success");
    const notice = vi.spyOn(toast, "info").mockReturnValue("notice");
    vi.mocked(copyShareLink).mockResolvedValue(false);
    vi.mocked(openSystemShare).mockResolvedValue("aborted");
    await shareQuickly(file, i18n.t);
    expect(notice).not.toHaveBeenCalled();
    vi.mocked(copyShareLink).mockResolvedValue(true);
    vi.mocked(openSystemShare).mockResolvedValue("unavailable");
    await shareQuickly(file, i18n.t);
    await shareQuickly(folder, i18n.t);
    expect(notice).toHaveBeenCalledTimes(1);
    expect(notice.mock.calls[0][0]).toContain(
      minutes === null ? "Never" : "Month",
    );
    expect(
      useUserPreferencesStore.getState().preferences
        .shareLinkExpirationNoticeShown,
    ).toBe("true");
  },
);

it("copies the link and then opens the system share for the same address", async () => {
  vi.spyOn(filesApi, "getShareLink").mockResolvedValue("/s/file-token");
  vi.spyOn(userPreferencesApi, "update").mockResolvedValue({});
  vi.spyOn(toast, "info").mockReturnValue("notice");
  const success = vi.spyOn(toast, "success").mockReturnValue("success");
  const failure = vi.spyOn(toast, "error").mockReturnValue("error");
  vi.mocked(copyShareLink).mockResolvedValue(true);
  vi.mocked(openSystemShare).mockResolvedValue("aborted");
  await shareQuickly(file, i18n.t);
  const url = `${window.location.origin}/s/file-token`;
  expect(copyShareLink).toHaveBeenLastCalledWith(url);
  expect(openSystemShare).toHaveBeenLastCalledWith(
    expect.objectContaining({ url, title: file.name }),
  );
  expect(success).toHaveBeenCalledOnce();
  expect(failure).not.toHaveBeenCalled();
});

it.each([
  ["unavailable", 1],
  ["aborted", 0],
  ["shared", 0],
] as const)(
  "reports a failed copy only when the link went nowhere (%s)",
  async (outcome, errors) => {
    vi.spyOn(filesApi, "getShareLink").mockResolvedValue("/s/file-token");
    vi.spyOn(userPreferencesApi, "update").mockResolvedValue({});
    vi.spyOn(toast, "info").mockReturnValue("notice");
    const failure = vi.spyOn(toast, "error").mockReturnValue("error");
    vi.mocked(copyShareLink).mockResolvedValue(false);
    vi.mocked(openSystemShare).mockResolvedValue(outcome);
    await shareQuickly(file, i18n.t);
    expect(failure).toHaveBeenCalledTimes(errors);
  },
);
