import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { beforeEach, expect, it, vi } from "vitest";
import { SignInFactorPage } from "./SignInFactorPage";

const { get, confirm, verify, success, setAuthenticated } = vi.hoisted(() => ({
  get: vi.fn(),
  confirm: vi.fn(),
  verify: vi.fn(),
  success: vi.fn(),
  setAuthenticated: vi.fn(),
}));

vi.mock("@features/auth", () => ({
  useAuth: () => ({ setAuthenticated }),
}));
vi.mock("@shared/ui/notifications", () => ({ toast: { success } }));
vi.mock("@shared/api/recoveryCodesApi", () => ({
  recoveryCodesApi: { confirm },
}));
vi.mock("@shared/api/signInFactorApi", () => ({
  signInFactorApi: {
    get,
    recover: async () => ({
      ticket: "ticket",
      setup: { secretBase32: "TEST", otpAuthUri: "otpauth://totp/test" },
    }),
    verify,
  },
}));
vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));

function LoginDestination() {
  const { state } = useLocation();
  return <div>Login {state.from}</div>;
}

beforeEach(() => {
  vi.resetAllMocks();
});

function renderFactor(hasTotp = true, hasPasskey = false) {
  get.mockResolvedValue({ hasTotp, hasPasskey, returnUrl: "/" });
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter
        initialEntries={[
          { pathname: "/login/factor", state: { from: "/files" } },
        ]}
      >
        <Routes>
          <Route path="/login/factor" element={<SignInFactorPage />} />
          <Route path="/login" element={<LoginDestination />} />
          <Route path="/files" element={<div>Files</div>} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

async function startRecovery() {
  fireEvent.click(await screen.findByText("profile:recovery.use"));
  fireEvent.change(screen.getByLabelText("profile:recovery.code"), {
    target: { value: "recovery-code" },
  });
  fireEvent.click(screen.getByText("firstRun.continueButton"));
  fireEvent.paste(await screen.findByLabelText("totp.confirm.digit 1"), {
    clipboardData: { getData: () => "123456" },
  });
}

it("returns to login with the original destination if sign-in expired after recovery", async () => {
  renderFactor();
  await startRecovery();
  verify.mockRejectedValueOnce({
    isAxiosError: true,
    response: { status: 400, data: { code: "sign_in_factor_expired" } },
  });
  fireEvent.click(screen.getByText("totp.confirm.button"));
  expect(await screen.findByText("Login /files")).toBeInTheDocument();
  expect(confirm).toHaveBeenCalledWith("ticket", "123456");
  expect(verify).toHaveBeenCalledWith("123456");
  expect(success).toHaveBeenCalledWith("profile:recovery.updatedSignInAgain");
  expect(setAuthenticated).not.toHaveBeenCalled();
});

it("finishes sign-in automatically while the challenge is active", async () => {
  renderFactor();
  await startRecovery();
  const user = { username: "member" };
  verify.mockResolvedValueOnce({ user, codes: [] });
  fireEvent.click(screen.getByText("totp.confirm.button"));
  expect(await screen.findByText("Files")).toBeInTheDocument();
  expect(setAuthenticated).toHaveBeenCalledWith(true, user);
  expect(success).not.toHaveBeenCalled();
});

it("keeps setup open if confirmation failed and allows another attempt", async () => {
  renderFactor();
  await startRecovery();
  confirm.mockRejectedValueOnce(new Error("invalid_totp"));
  fireEvent.click(screen.getByText("totp.confirm.button"));
  expect(
    await screen.findByText("profile:recovery.confirmFailed"),
  ).toBeInTheDocument();
  expect(verify).not.toHaveBeenCalled();
  expect(success).not.toHaveBeenCalled();
  verify.mockResolvedValueOnce({ user: { username: "member" }, codes: [] });
  fireEvent.click(screen.getByText("totp.confirm.button"));
  expect(await screen.findByText("Files")).toBeInTheDocument();
  expect(confirm).toHaveBeenCalledTimes(2);
});

it("allows a passkey-only user to retry with the new authenticator without reusing the ticket", async () => {
  renderFactor(false, true);
  await startRecovery();
  verify.mockRejectedValueOnce(new Error("verification failed"));
  fireEvent.click(screen.getByText("totp.confirm.button"));
  expect(await screen.findByText("errorMessage")).toBeInTheDocument();
  expect(success).not.toHaveBeenCalled();
  expect(screen.queryByText("totp.confirm.button")).not.toBeInTheDocument();
  fireEvent.paste(await screen.findByLabelText("twoFactor.digit 1"), {
    clipboardData: { getData: () => "654321" },
  });
  verify.mockResolvedValueOnce({ user: { username: "member" }, codes: [] });
  fireEvent.click(screen.getByText("loginButton"));
  expect(await screen.findByText("Files")).toBeInTheDocument();
  expect(verify).toHaveBeenLastCalledWith("654321");
  expect(get).toHaveBeenCalledTimes(1);
  expect(confirm).toHaveBeenCalledTimes(1);
});
