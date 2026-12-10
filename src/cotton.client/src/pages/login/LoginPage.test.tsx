import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, expect, it, vi } from "vitest";
import { useServerInfoStore } from "@shared/store/serverInfoStore";
import { LoginPage } from "./LoginPage";

vi.mock("@features/auth", () => ({
  useAuth: () => ({ phase: "anonymous", setAuthenticated: vi.fn() }),
}));

vi.mock("@shared/api/queries/oidc", () => ({
  usePublicOidcProvidersQuery: () => ({ data: [] }),
}));

vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));

afterEach(() => useServerInfoStore.getState().reset());

it.each([
  { firstRun: false, passwordHint: "current-password" },
  { firstRun: true, passwordHint: "new-password" },
])("uses $passwordHint for password autofill", ({ firstRun, passwordHint }) => {
  useServerInfoStore.setState({
    loaded: true,
    data: {
      canCreateInitialAdmin: firstRun,
      exemptOpenIdFromTwoFactor: false,
    requireTwoFactor: false,
      isPublicInstance: false,
      instanceIdHash: "test-instance",
      product: "Cotton",
    },
  });

  render(
    <MemoryRouter>
      <LoginPage />
    </MemoryRouter>,
  );

  const username = screen.getByLabelText("usernameLabel");
  const password = screen.getByLabelText("passwordLabel");
  expect(username).toHaveAttribute("name", "username");
  expect(username).toHaveAttribute("autocomplete", "username");
  expect(password).toHaveAttribute("name", "password");
  expect(password).toHaveAttribute("autocomplete", passwordHint);
  expect(password.closest("form")).not.toHaveAttribute("autocomplete", "off");
});
