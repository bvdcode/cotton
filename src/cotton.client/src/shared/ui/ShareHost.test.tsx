import { ThemeProvider } from "@mui/material/styles";
import {
  act,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { MemoryRouter, useNavigate } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { useShare } from "../hooks/useShare";
import { useShareStore } from "../store/shareStore";
import { useUserPreferencesStore } from "../store/userPreferencesStore";
import { lightTheme } from "../theme/lightTheme";
import { shareQuickly } from "../utils/shareQuickly";
import { ShareHost } from "./ShareHost";

vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));
vi.mock("../utils/shareQuickly", () => ({ shareQuickly: vi.fn() }));
vi.mock("../api/userPreferencesApi", () => ({
  isSelfPreferenceUpdateToken: () => false,
  userPreferencesApi: {
    update: vi.fn(async (patch: Record<string, string>) => patch),
  },
}));
vi.mock("./ShareLinkDialog", () => ({
  ShareLinkDialog: ({ target }: { target: { name: string } }) => (
    <div role="dialog" aria-label={target.name} />
  ),
}));

const target = { kind: "folder", id: "folder-1", name: "Books" } as const;

const Page = () => {
  const { share, openShareDialog } = useShare();
  const navigate = useNavigate();
  return (
    <>
      <button onClick={() => share(target)}>click</button>
      <button onClick={() => openShareDialog(target)}>hold</button>
      <button onClick={() => navigate("/elsewhere")}>leave</button>
      <ShareHost />
    </>
  );
};

const press = (name: string) =>
  fireEvent.click(screen.getByRole("button", { name }));
const setPreferences = (preferences: Record<string, string>) =>
  act(() => useUserPreferencesStore.getState().hydrateFromRemote(preferences));
const storedMode = () =>
  useUserPreferencesStore.getState().preferences.shareClickMode;

beforeEach(() => {
  vi.clearAllMocks();
  useShareStore.setState({ view: null });
  useUserPreferencesStore.getState().reset();
  render(
    <ThemeProvider theme={lightTheme}>
      <MemoryRouter>
        <Page />
      </MemoryRouter>
    </ThemeProvider>,
  );
});

describe("sharing by a click", () => {
  it("sends the link at once in the quick mode", () => {
    setPreferences({ shareClickMode: "quick" });
    press("click");
    expect(shareQuickly).toHaveBeenCalledWith(target, expect.any(Function));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("opens the window in the dialog mode and closes it on navigation", () => {
    setPreferences({ shareClickMode: "dialog" });
    press("click");
    expect(screen.getByRole("dialog", { name: "Books" })).toBeInTheDocument();
    expect(shareQuickly).not.toHaveBeenCalled();
    press("leave");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("opens the window on a hold without asking", () => {
    press("hold");
    expect(screen.getByRole("dialog", { name: "Books" })).toBeInTheDocument();
    expect(storedMode()).toBeUndefined();
  });

  it("asks once, stores the answer and carries on with it", () => {
    press("click");
    expect(shareQuickly).not.toHaveBeenCalled();
    fireEvent.click(
      screen.getByRole("button", { name: /share\.clickMode\.quick/ }),
    );
    expect(storedMode()).toBe("quick");
    expect(shareQuickly).toHaveBeenCalledTimes(1);
    press("click");
    expect(shareQuickly).toHaveBeenCalledTimes(2);
  });

  it("stores and shares nothing when the question is dismissed", async () => {
    press("click");
    fireEvent.click(
      screen.getByRole("button", { name: "common:actions.cancel" }),
    );
    await waitFor(() => expect(useShareStore.getState().view).toBeNull());
    expect(storedMode()).toBeUndefined();
    expect(shareQuickly).not.toHaveBeenCalled();
  });
});
