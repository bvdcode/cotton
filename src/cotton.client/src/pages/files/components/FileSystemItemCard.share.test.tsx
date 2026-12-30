import { fireEvent, render, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { useShareStore } from "@shared/store/shareStore";
import { FileSystemItemCard } from "./FileSystemItemCard";

vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));

const target = { kind: "file", id: "file-1", name: "Photo.jpg" } as const;

beforeEach(() => {
  vi.stubGlobal(
    "ResizeObserver",
    class {
      observe(): void {}
      disconnect(): void {}
    },
  );
});

describe("FileSystemItemCard sharing", () => {
  it("opens options separately from the share action and does not navigate the card", () => {
    const share = vi.fn();
    const navigate = vi.fn();
    render(
      <FileSystemItemCard
        title="Photo.jpg"
        icon={null}
        onClick={navigate}
        actions={[
          { icon: null, tooltip: "Share", onClick: share, shareTarget: target },
        ]}
      />,
    );
    const menuButton =
      document.querySelector<HTMLButtonElement>(".card-menu-button");
    if (!menuButton) {
      throw new Error("Menu button missing");
    }
    fireEvent.click(menuButton);
    fireEvent.click(
      screen.getByRole("button", { name: "share.options.title" }),
    );
    expect(useShareStore.getState().view).toMatchObject({
      step: "dialog",
      target,
    });
    expect(share).not.toHaveBeenCalled();
    fireEvent.click(menuButton);
    fireEvent.click(screen.getByRole("menuitem", { name: /Share/ }));
    expect(share).toHaveBeenCalledExactlyOnceWith(
      expect.objectContaining({ size: expect.any(Number) }),
    );
    expect(navigate).not.toHaveBeenCalled();
  });
});
