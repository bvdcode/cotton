import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ShareClickModeDialog } from "./ShareClickModeDialog";

vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));

afterEach(() => vi.restoreAllMocks());

describe("ShareClickModeDialog", () => {
  it.each([
    ["share.clickMode.quick", "quick"],
    ["share.clickMode.dialog", "dialog"],
  ] as const)("selects %s", (label, mode) => {
    const onSelect = vi.fn();

    render(<ShareClickModeDialog onSelect={onSelect} onClose={vi.fn()} />);
    fireEvent.click(screen.getByRole("button", { name: new RegExp(label) }));

    expect(onSelect).toHaveBeenCalledExactlyOnceWith(mode);
  });

  it("closes on Escape without selecting a mode", async () => {
    const onSelect = vi.fn();
    const onClose = vi.fn();

    render(<ShareClickModeDialog onSelect={onSelect} onClose={onClose} />);
    fireEvent.keyDown(screen.getByRole("dialog"), { key: "Escape" });

    await waitFor(() => expect(onClose).toHaveBeenCalledExactlyOnceWith());
    expect(onSelect).not.toHaveBeenCalled();
  });

  it("closes from Cancel without selecting a mode", async () => {
    const onSelect = vi.fn();
    const onClose = vi.fn();

    render(<ShareClickModeDialog onSelect={onSelect} onClose={onClose} />);
    fireEvent.click(
      screen.getByRole("button", { name: "common:actions.cancel" }),
    );

    await waitFor(() => expect(onClose).toHaveBeenCalledExactlyOnceWith());
    expect(onSelect).not.toHaveBeenCalled();
  });
});
