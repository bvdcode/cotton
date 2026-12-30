import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import {
  fireEvent,
  render as renderPlain,
  screen,
  waitFor,
} from "@testing-library/react";
import type { ReactElement, ReactNode } from "react";
import { AxiosError } from "axios";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { filesApi } from "@shared/api/filesApi";
import { layoutsApi } from "@shared/api/layoutsApi";
import { useUserPreferencesStore } from "@shared/store/userPreferencesStore";
import { createHttpResponse } from "../../../test/httpFixtures";
import { ShareLinkDialog } from "@shared/ui/ShareLinkDialog";

const addPerson = vi.hoisted(() => vi.fn());

vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));

vi.mock("@shared/api/filesApi", () => ({
  filesApi: { getShareLink: vi.fn() },
}));
vi.mock("@shared/api/layoutsApi", () => ({
  layoutsApi: { getNodeShareLink: vi.fn() },
}));
vi.mock("@shared/api/queries/nodeSharing", () => ({
  useNodeSharesQuery: () => ({
    isPending: false,
    isError: false,
    isSuccess: true,
    data: [],
  }),
  useAddNodeShareMutation: () => ({ isPending: false, mutate: addPerson }),
  useRemoveNodeShareMutation: () => ({ isPending: false, mutate: vi.fn() }),
}));

const target = { kind: "file", id: "file-1", name: "Photo.jpg" } as const;

afterEach(() => vi.unstubAllGlobals());

const render = (ui: ReactElement) => {
  const client = new QueryClient();
  return renderPlain(ui, {
    wrapper: ({ children }: { children: ReactNode }) => (
      <QueryClientProvider client={client}>{children}</QueryClientProvider>
    ),
  });
};

const findLink = (value: string) =>
  waitFor(() =>
    expect(
      screen.getByRole("textbox", { name: "share.options.link" }),
    ).toHaveValue(value ? `${window.location.origin}/s/${value}` : ""),
  );

const createButton = () =>
  screen.findByRole("button", { name: "share.options.create" });

const selectUnit = (unit: string) => {
  fireEvent.mouseDown(
    screen.getByRole("combobox", { name: "share.options.unit" }),
  );
  fireEvent.click(
    screen.getByRole("option", { name: `share.options.units.${unit}` }),
  );
};

beforeEach(() => {
  vi.stubGlobal(
    "ResizeObserver",
    class {
      observe(): void {}
      disconnect(): void {}
    },
  );
  vi.clearAllMocks();
  addPerson.mockClear();
  useUserPreferencesStore
    .getState()
    .hydrateFromRemote({ shareLinkExpireAfterMinutes: "1440" });
  vi.mocked(filesApi.getShareLink).mockResolvedValue("/s/photo-link");
  vi.mocked(layoutsApi.getNodeShareLink).mockResolvedValue("/s/folder-link");
});

describe("ShareLinkDialog", () => {
  it("keeps People out of file targets and encrypted folders", () => {
    const { rerender } = render(
      <ShareLinkDialog target={target} onClose={vi.fn()} />,
    );
    expect(
      screen.queryByRole("textbox", { name: "share.people.username" }),
    ).not.toBeInTheDocument();
    rerender(
      <ShareLinkDialog
        target={{
          kind: "folder",
          id: "folder-1",
          name: "Encrypted",
          encrypted: true,
        }}
        onClose={vi.fn()}
      />,
    );
    expect(
      screen.queryByRole("textbox", { name: "share.people.username" }),
    ).not.toBeInTheDocument();
  });

  it("adds a person with Enter without creating another link", async () => {
    render(
      <ShareLinkDialog
        target={{ kind: "folder", id: "folder-1", name: "Shared" }}
        onClose={vi.fn()}
      />,
    );
    await findLink("folder-link");
    const username = screen.getByRole("textbox", {
      name: "share.people.username",
    });
    fireEvent.change(username, { target: { value: "  alice  " } });
    fireEvent.keyDown(username, { key: "Enter" });
    expect(addPerson).toHaveBeenCalledWith("alice", expect.anything());
    expect(layoutsApi.getNodeShareLink).toHaveBeenCalledTimes(1);
  });

  it.each([
    [7, "weeks", 1],
    [30, "months", 1],
    [90, "months", 3],
    [365, "years", 1],
    [1095, "years", 3],
    [3650, "years", 10],
  ])(
    "keeps the profile duration of %s days in compact units",
    async (days, unit, value) => {
      useUserPreferencesStore.getState().hydrateFromRemote({
        shareLinkExpireAfterMinutes: String(days * 24 * 60),
      });
      render(<ShareLinkDialog target={target} onClose={vi.fn()} />);
      expect(screen.getByRole("dialog")).toHaveAccessibleName(
        `common:actions.share · ${target.name}`,
      );
      expect(screen.getByRole("spinbutton")).toHaveValue(value);
      expect(screen.getByRole("combobox")).toHaveTextContent(
        `share.options.units.${unit}`,
      );
      await findLink("photo-link");
      expect(filesApi.getShareLink).toHaveBeenCalledExactlyOnceWith(
        target.id,
        days * 24 * 60,
        "",
      );
    },
  );

  it("allows hidden content only with uploads and sends both permissions", async () => {
    render(
      <ShareLinkDialog
        target={{ kind: "folder", id: "folder", name: "Uploads" }}
        onClose={vi.fn()}
      />,
    );
    await findLink("folder-link");
    const uploads = screen.getByRole("switch", {
      name: "share.options.allowUpload",
    });
    const hidden = screen.getByRole("switch", {
      name: "share.options.hideFolderContent",
    });
    expect(hidden).toBeDisabled();
    fireEvent.click(uploads);
    fireEvent.click(hidden);
    expect(hidden).toBeChecked();
    fireEvent.click(uploads);
    expect(hidden).not.toBeChecked();
    expect(hidden).toBeDisabled();
    fireEvent.click(uploads);
    fireEvent.click(hidden);
    fireEvent.click(await createButton());
    await waitFor(() =>
      expect(
        screen.queryByRole("button", { name: "share.options.create" }),
      ).not.toBeInTheDocument(),
    );
    expect(layoutsApi.getNodeShareLink).toHaveBeenLastCalledWith(
      "folder",
      1440,
      "",
      true,
      true,
    );
  });

  it("hides a link that no longer matches the settings until a new one exists", async () => {
    render(
      <ShareLinkDialog
        target={{ kind: "folder", id: "folder", name: "Uploads" }}
        onClose={vi.fn()}
      />,
    );
    await findLink("folder-link");
    const permission = screen.getByRole("switch", {
      name: "share.options.allowUpload",
    });
    expect(permission).not.toBeChecked();
    fireEvent.click(permission);
    await findLink("");
    expect(
      screen.getByRole("button", { name: "common:actions.copy" }),
    ).toBeDisabled();
    fireEvent.click(await createButton());
    await waitFor(() =>
      expect(
        screen.queryByRole("button", { name: "share.options.create" }),
      ).not.toBeInTheDocument(),
    );
    expect(layoutsApi.getNodeShareLink).toHaveBeenLastCalledWith(
      "folder",
      1440,
      "",
      true,
      false,
    );
    await findLink("folder-link");
    expect(permission).toBeEnabled();
  });

  it("keeps standard Escape closing available", async () => {
    const close = vi.fn();
    render(<ShareLinkDialog target={target} onClose={close} />);
    fireEvent.keyDown(
      screen.getByRole("textbox", { name: "share.options.name" }),
      {
        key: "Escape",
        code: "Escape",
      },
    );
    await waitFor(() => expect(close).toHaveBeenCalledTimes(1));
  });
  it("creates a named file link with custom duration without changing profile defaults", async () => {
    render(<ShareLinkDialog target={target} onClose={vi.fn()} />);
    expect(
      screen.queryByRole("switch", { name: "share.options.allowUpload" }),
    ).not.toBeInTheDocument();
    await findLink("photo-link");
    expect(screen.getByRole("spinbutton")).toHaveValue(1);
    fireEvent.change(
      screen.getByRole("textbox", { name: "share.options.name" }),
      { target: { value: "  holiday-Фото  " } },
    );
    fireEvent.change(screen.getByRole("spinbutton"), {
      target: { value: "2" },
    });
    selectUnit("hours");
    fireEvent.click(await createButton());
    await waitFor(() =>
      expect(
        screen.queryByRole("button", { name: "share.options.create" }),
      ).not.toBeInTheDocument(),
    );
    expect(filesApi.getShareLink).toHaveBeenLastCalledWith(
      "file-1",
      120,
      "holiday-Фото",
    );
    expect(
      useUserPreferencesStore.getState().preferences
        .shareLinkExpireAfterMinutes,
    ).toBe("1440");
    expect(layoutsApi.getNodeShareLink).not.toHaveBeenCalled();
  });

  it("copies the link that was created on opening without regenerating it", async () => {
    const copy = vi.fn().mockResolvedValue(undefined);
    vi.stubGlobal("navigator", { clipboard: { writeText: copy } });
    render(
      <ShareLinkDialog
        target={{ kind: "folder", id: "folder-1", name: "Books" }}
        onClose={vi.fn()}
      />,
    );
    await findLink("folder-link");
    expect(
      screen.queryByRole("button", { name: "share.options.create" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: "common:actions.share" }),
    ).not.toBeInTheDocument();
    fireEvent.click(
      screen.getByRole("button", { name: "common:actions.copy" }),
    );
    await waitFor(() =>
      expect(copy).toHaveBeenCalledWith(
        `${window.location.origin}/s/folder-link`,
      ),
    );
    expect(layoutsApi.getNodeShareLink).toHaveBeenCalledExactlyOnceWith(
      "folder-1",
      1440,
      "",
      false,
      false,
    );
  });

  it("creates unlimited links", async () => {
    render(<ShareLinkDialog target={target} onClose={vi.fn()} />);
    await findLink("photo-link");
    selectUnit("never");
    expect(screen.queryByRole("spinbutton")).not.toBeInTheDocument();
    fireEvent.click(await createButton());
    await waitFor(() =>
      expect(filesApi.getShareLink).toHaveBeenLastCalledWith(
        "file-1",
        null,
        "",
      ),
    );
  });

  it("sends the created link to the system share", async () => {
    const send = vi.fn().mockResolvedValue(undefined);
    vi.stubGlobal("navigator", { share: send });
    render(<ShareLinkDialog target={target} onClose={vi.fn()} />);
    await findLink("photo-link");
    fireEvent.click(
      screen.getByRole("button", { name: "common:actions.share" }),
    );
    expect(send).toHaveBeenCalledExactlyOnceWith(
      expect.objectContaining({
        title: target.name,
        url: `${window.location.origin}/s/photo-link`,
      }),
    );
  });

  it("lets a failed first link be requested again", async () => {
    vi.mocked(filesApi.getShareLink).mockRejectedValueOnce(
      new Error("offline"),
    );
    render(<ShareLinkDialog target={target} onClose={vi.fn()} />);
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "share.errors.link",
    );
    fireEvent.click(await createButton());
    await findLink("photo-link");
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("keeps the form editable when the custom address is already taken", async () => {
    render(<ShareLinkDialog target={target} onClose={vi.fn()} />);
    await findLink("photo-link");
    vi.mocked(filesApi.getShareLink).mockRejectedValueOnce(
      new AxiosError("Conflict", "409", undefined, undefined, {
        ...createHttpResponse({}),
        status: 409,
      }),
    );
    fireEvent.change(
      screen.getByRole("textbox", { name: "share.options.name" }),
      { target: { value: "photo" } },
    );
    fireEvent.click(await createButton());
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "share.options.nameTaken",
    );
    fireEvent.change(
      screen.getByRole("textbox", { name: "share.options.name" }),
      { target: { value: "photo-2" } },
    );
    fireEvent.click(await createButton());
    await waitFor(() =>
      expect(
        screen.queryByRole("button", { name: "share.options.create" }),
      ).not.toBeInTheDocument(),
    );
    expect(filesApi.getShareLink).toHaveBeenLastCalledWith(
      "file-1",
      1440,
      "photo-2",
    );
  });

  it("rejects URL delimiters and durations outside server limits", async () => {
    render(<ShareLinkDialog target={target} onClose={vi.fn()} />);
    await findLink("photo-link");
    fireEvent.change(
      screen.getByRole("textbox", { name: "share.options.name" }),
      { target: { value: "books?x=1" } },
    );
    const create = await createButton();
    expect(create).toBeDisabled();
    fireEvent.change(
      screen.getByRole("textbox", { name: "share.options.name" }),
      { target: { value: "" } },
    );
    for (const value of ["0", "-1", "3651", ""]) {
      fireEvent.change(screen.getByRole("spinbutton"), { target: { value } });
      expect(create).toBeDisabled();
    }
    fireEvent.change(screen.getByRole("spinbutton"), {
      target: { value: "3650" },
    });
    expect(await createButton()).toBeEnabled();
    expect(filesApi.getShareLink).toHaveBeenCalledTimes(1);
  });

  it("preserves unlimited profile defaults", () => {
    useUserPreferencesStore
      .getState()
      .hydrateFromRemote({ shareLinkExpireAfterMinutes: "null" });
    render(<ShareLinkDialog target={target} onClose={vi.fn()} />);
    expect(screen.getByRole("combobox")).toHaveTextContent(
      "share.options.units.never",
    );
    expect(screen.queryByRole("spinbutton")).not.toBeInTheDocument();
  });
});
