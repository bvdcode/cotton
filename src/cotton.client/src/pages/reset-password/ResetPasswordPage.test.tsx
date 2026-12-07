import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { expect, it, vi } from "vitest";
import { ResetPasswordPage } from "./ResetPasswordPage";

vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));

it("marks both reset fields for new password autofill", () => {
  render(
    <MemoryRouter initialEntries={["/reset-password?token=test-token"]}>
      <ResetPasswordPage />
    </MemoryRouter>,
  );

  const password = screen.getByLabelText("newPassword");
  const confirmation = screen.getByLabelText("confirmPassword");
  expect(password).toHaveAttribute("name", "new-password");
  expect(confirmation).toHaveAttribute("name", "confirm-password");
  expect(password).toHaveAttribute("autocomplete", "new-password");
  expect(confirmation).toHaveAttribute("autocomplete", "new-password");
  expect(password.closest("form")).not.toHaveAttribute("autocomplete", "off");
});
