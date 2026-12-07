import { fireEvent, render, screen } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import { authApi } from "../../../shared/api/authApi";
import { ChangePasswordCard } from "./ChangePasswordCard";

vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));

afterEach(() => vi.restoreAllMocks());

it("masks all password fields again after a successful password change", async () => {
  const changePassword = vi
    .spyOn(authApi, "changePassword")
    .mockResolvedValue(undefined);
  render(<ChangePasswordCard />);
  fireEvent.click(screen.getByRole("button", { name: /password\.title/ }));

  const fields = [
    await screen.findByLabelText("password.old"),
    screen.getByLabelText("password.new"),
    screen.getByLabelText("password.confirm"),
  ];
  for (const field of fields) {
    expect(field).toHaveAttribute("type", "password");
  }

  fireEvent.change(fields[0], { target: { value: "old-password" } });
  fireEvent.change(fields[1], { target: { value: "new-password" } });
  fireEvent.change(fields[2], { target: { value: "new-password" } });
  for (const toggle of screen.getAllByRole("button", { name: "password.show" })) {
    fireEvent.click(toggle);
  }
  for (const field of fields) {
    expect(field).toHaveAttribute("type", "text");
  }

  fireEvent.click(screen.getByRole("button", { name: "password.save" }));
  await screen.findByText("password.success");
  expect(changePassword).toHaveBeenCalledWith({
    oldPassword: "old-password",
    newPassword: "new-password",
  });
  for (const field of fields) {
    expect(field).toHaveValue("");
    expect(field).toHaveAttribute("type", "password");
  }
});
