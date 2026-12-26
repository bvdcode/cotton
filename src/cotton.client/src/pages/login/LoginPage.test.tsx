import { fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { afterEach, expect, it, vi } from "vitest";
import { useServerInfoStore } from "@shared/store/serverInfoStore";
import { LoginPage } from "./LoginPage";
import { RecoverFactorPage } from "./RecoverFactorPage";
import { readStringProperty } from "@shared/utils/typeGuards";

vi.mock("@features/auth", () => ({
  useAuth: () => ({ phase: "anonymous", setAuthenticated: vi.fn() }),
}));

vi.mock("./components/OidcProviderButtons", () => ({
  OidcProviderButtons: ({
    returnUrl,
    visible,
  }: {
    returnUrl: string;
    visible: boolean;
  }) => visible && <span>{returnUrl}</span>,
}));

vi.mock("@shared/api/recoveryCodesApi", () => ({
  recoveryCodesApi: {
    begin: async () => ({
      ticket: "ticket",
      setup: { secretBase32: "TEST", otpAuthUri: "otpauth://totp/test" },
    }),
    confirm: async () => {},
  },
}));

vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));

afterEach(() => useServerInfoStore.getState().reset());

function setServerInfo(firstRun: boolean) {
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
}

it.each([
  { firstRun: false, passwordHint: "current-password" },
  { firstRun: true, passwordHint: "new-password" },
])("uses $passwordHint for password autofill", ({ firstRun, passwordHint }) => {
  setServerInfo(firstRun);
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

function LoginWithDestination() {
  const location = useLocation();
  return (
    <>
      <LoginPage />
      <output>{readStringProperty(location.state, "from")}</output>
    </>
  );
}

it.each(["cancel", "confirm"])(
  "retains the app destination on recovery %s",
  async (action) => {
    setServerInfo(false);
    const from = "/oauth/app-code/123?view=detail&lang=en";
    render(
      <MemoryRouter initialEntries={[{ pathname: "/login", state: { from } }]}>
        <Routes>
          <Route path="/login" element={<LoginWithDestination />} />
          <Route path="/login/recover" element={<RecoverFactorPage />} />
        </Routes>
      </MemoryRouter>,
    );
    fireEvent.click(screen.getByText("recovery.use"));
    expect(
      await screen.findByText(
        `/login/recover?from=${encodeURIComponent(from)}`,
      ),
    ).toBeInTheDocument();
    if (action === "cancel") {
      fireEvent.click(screen.getByText("common:actions.cancel"));
    } else {
      fireEvent.change(screen.getByLabelText(/login:usernameLabel/), {
        target: { value: "alice" },
      });
      fireEvent.change(screen.getByLabelText(/login:passwordLabel/), {
        target: { value: "password" },
      });
      fireEvent.change(screen.getByLabelText(/recovery\.code/), {
        target: { value: "recovery-code" },
      });
      fireEvent.click(screen.getByText("login:firstRun.continueButton"));
      fireEvent.paste(await screen.findByLabelText("totp.confirm.digit 1"), {
        clipboardData: { getData: () => "123456" },
      });
      fireEvent.click(screen.getByText("totp.confirm.button"));
    }
    expect(await screen.findByRole("status")).toHaveTextContent(from);
  },
);
