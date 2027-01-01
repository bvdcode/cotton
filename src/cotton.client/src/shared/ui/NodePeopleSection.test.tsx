import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { NodePeopleSection } from "./NodePeopleSection";

const mocks = vi.hoisted(() => ({
  shares: [] as ShareFixture[],
  addError: false,
  add: vi.fn(),
  remove: vi.fn(),
}));

interface ShareFixture {
  id: string;
  userId: string;
  username: string;
  permission: "Viewer" | "Editor";
}

vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));
vi.mock("material-ui-confirm", () => ({
  useConfirm: () => vi.fn().mockResolvedValue({ confirmed: true }),
}));
vi.mock("@shared/api/queries/nodeSharing", () => ({
  useNodeSharesQuery: () => ({
    isPending: false,
    isError: false,
    isSuccess: true,
    data: mocks.shares,
  }),
  useSetNodeShareMutation: () => ({
    isPending: false,
    mutate: (
      input: { username: string; permission: string },
      options: { onSuccess?: () => void; onError: (error: Error) => void },
    ) => {
      mocks.add(input);
      if (mocks.addError) {
        options.onError(new Error("refused"));
      } else {
        options.onSuccess?.();
      }
    },
  }),
  useRemoveNodeShareMutation: () => ({
    isPending: false,
    mutate: (_userId: string, options: { onError: (error: Error) => void }) => {
      mocks.remove(_userId);
      void options;
    },
  }),
}));

beforeEach(() => {
  mocks.shares = [];
  mocks.addError = false;
  mocks.add.mockClear();
  mocks.remove.mockClear();
});

const alice: ShareFixture = {
  id: "share-1",
  userId: "user-1",
  username: "alice",
  permission: "Viewer",
};

const chooseEditing = async () => {
  fireEvent.mouseDown(
    await screen.findByRole("combobox", { name: "share.people.permission" }),
  );
  fireEvent.click(
    await screen.findByRole("option", { name: "share.people.editor" }),
  );
};

describe("NodePeopleSection", () => {
  it("trims and adds a username with Enter", async () => {
    render(<NodePeopleSection nodeId="folder-1" />);
    const field = await screen.findByRole("textbox", {
      name: "share.people.username",
    });
    fireEvent.change(field, { target: { value: "  alice  " } });
    fireEvent.keyDown(field, { key: "Enter" });
    await waitFor(() =>
      expect(mocks.add).toHaveBeenCalledWith({
        username: "alice",
        permission: "Viewer",
      }),
    );
  });

  it("shows a translated message when the server refuses", async () => {
    mocks.addError = true;
    render(<NodePeopleSection nodeId="folder-1" />);
    const field = await screen.findByRole("textbox", {
      name: "share.people.username",
    });
    fireEvent.change(field, { target: { value: "missing" } });
    fireEvent.click(screen.getByRole("button", { name: "share.people.add" }));
    await waitFor(() =>
      expect(screen.getByRole("alert")).toHaveTextContent(
        "share.people.addError",
      ),
    );
  });

  it("removes a person after confirmation", async () => {
    mocks.shares = [alice];
    render(<NodePeopleSection nodeId="folder-1" />);
    await screen.findByText("alice");
    fireEvent.click(
      screen.getByRole("button", { name: "share.people.remove" }),
    );
    await waitFor(() => expect(mocks.remove).toHaveBeenCalledWith("user-1"));
  });

  it("changes what a person may do", async () => {
    mocks.shares = [alice];
    render(<NodePeopleSection nodeId="folder-1" />);
    await chooseEditing();
    expect(mocks.add).toHaveBeenCalledWith({
      username: "alice",
      permission: "Editor",
    });
  });

  it("shows a message when the access could not be changed", async () => {
    mocks.shares = [alice];
    mocks.addError = true;
    render(<NodePeopleSection nodeId="folder-1" />);
    await chooseEditing();
    expect(screen.getByRole("alert")).toHaveTextContent(
      "share.people.updateError",
    );
  });
});
