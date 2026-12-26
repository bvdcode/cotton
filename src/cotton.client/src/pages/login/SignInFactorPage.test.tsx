import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { beforeEach, expect, it, vi } from "vitest";
import { SignInFactorPage } from "./SignInFactorPage";

const {
  get,
  cancel,
  confirm,
  verify,
  success,
  error,
  setAuthenticated,
  recover,
  usePasskey,
  setup,
} = vi.hoisted(() => ({
  get: vi.fn(),
  usePasskey: vi.fn(),
  setup: vi.fn(async () => ({
    secretBase32: "EXAMPLE",
    otpAuthUri: "otpauth://totp/example",
  })),
  recover: vi.fn(async () => ({
    ticket: "ticket",
    setup: { secretBase32: "TEST", otpAuthUri: "otpauth://totp/test" },
  })),
  cancel: vi.fn(),
  confirm: vi.fn(),
  verify: vi.fn(),
  success: vi.fn(),
  error: vi.fn(),
  setAuthenticated: vi.fn(),
}));

vi.mock("@shared/passkeys/webauthn", () => ({
  isPasskeySupported: () => true,
}));
vi.mock("@features/auth", () => ({
  useAuth: () => ({ setAuthenticated }),
}));
vi.mock("@shared/ui/notifications", () => ({ toast: { success, error } }));
vi.mock("@shared/api/recoveryCodesApi", () => ({
  recoveryCodesApi: { confirm },
}));
vi.mock("@shared/api/signInFactorApi", () => ({
  createSignInFactorApi: (attemptId: string) => ({
    attemptId,
    get,
    cancel,
    recover,
    setup,
    usePasskey,
    verify,
  }),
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

function renderFactor(
  hasTotp = true,
  hasPasskey = false,
  from: string | null = "/files",
) {
  get.mockResolvedValue({ hasTotp, hasPasskey, returnUrl: "/settings" });
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter
        initialEntries={[
          {
            pathname: "/login/factor",
            hash: "#0123456789abcdef0123456789abcdef",
            state: { from },
          },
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

async function enterRecoveryCode() {
  fireEvent.click(await screen.findByText("profile:recovery.use"));
  fireEvent.change(screen.getByLabelText("profile:recovery.code"), {
    target: { value: "recovery-code" },
  });
  fireEvent.click(screen.getByText("firstRun.continueButton"));
}

async function startRecovery() {
  await enterRecoveryCode();
  fireEvent.paste(await screen.findByLabelText("totp.confirm.digit 1"), {
    clipboardData: { getData: () => "123456" },
  });
}

async function submitCode(code = "123456") {
  fireEvent.paste(await screen.findByLabelText("twoFactor.digit 1"), {
    clipboardData: { getData: () => code },
  });
  fireEvent.click(screen.getByText("loginButton"));
}

it.each(["read", "cancel"])(
  "leaves a stale tab on %s without signing in",
  async (action) => {
    const expired = {
      isAxiosError: true,
      response: { status: 400, data: { code: "sign_in_factor_expired" } },
    };
    if (action === "read") {
      get.mockRejectedValueOnce(expired);
    } else {
      cancel.mockRejectedValueOnce(expired);
    }
    renderFactor();
    if (action === "cancel") {
      fireEvent.click(await screen.findByText("common:actions.cancel"));
    }
    expect(await screen.findByText("Login /files")).toBeInTheDocument();
    expect(error).toHaveBeenCalledWith("twoFactor.expired");
    expect(setAuthenticated).not.toHaveBeenCalled();
  },
);

it.each([
  ["/files", "/files"],
  [null, "/settings"],
])(
  "restarts an expired sign-in and keeps the destination for %s",
  async (from, expected) => {
    renderFactor(true, false, from);
    verify.mockRejectedValueOnce({
      isAxiosError: true,
      response: { status: 400, data: { code: "sign_in_factor_expired" } },
    });
    await submitCode();
    expect(await screen.findByText("Login " + expected)).toBeInTheDocument();
    expect(error).toHaveBeenCalledWith("twoFactor.expired");
    expect(success).not.toHaveBeenCalled();
    expect(confirm).not.toHaveBeenCalled();
  },
);

it.each([
  ["invalid_totp", "twoFactor.invalid"],
  ["totp_locked", "twoFactor.locked"],
])("shows the specific error for %s", async (code, key) => {
  renderFactor();
  verify.mockRejectedValueOnce({
    isAxiosError: true,
    response: { status: 403, data: { code } },
  });
  await submitCode();
  expect(await screen.findByText(key)).toBeInTheDocument();
  expect(setAuthenticated).not.toHaveBeenCalled();
  expect(confirm).not.toHaveBeenCalled();
});

it("clears the rejected sign-in code when setting up a replacement authenticator", async () => {
  renderFactor();
  verify.mockRejectedValueOnce({
    isAxiosError: true,
    response: { status: 403, data: { code: "invalid_totp" } },
  });
  await submitCode();
  await screen.findByText("twoFactor.invalid");
  await enterRecoveryCode();

  const digits = await screen.findAllByLabelText(/totp\.confirm\.digit/);
  expect(digits).toHaveLength(6);
  for (const digit of digits) {
    expect(digit).toHaveValue("");
  }
  expect(confirm).not.toHaveBeenCalled();
});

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

it("returns to recovery code entry when the recovery ticket expired", async () => {
  renderFactor();
  await startRecovery();
  confirm.mockRejectedValueOnce({
    isAxiosError: true,
    response: { status: 409, data: { code: "factor_recovery_expired" } },
  });
  fireEvent.click(screen.getByText("totp.confirm.button"));
  expect(
    await screen.findByText("profile:recovery.expired"),
  ).toBeInTheDocument();
  expect(screen.getByLabelText("profile:recovery.code")).toHaveValue("");
  expect(screen.queryByText("totp.confirm.button")).not.toBeInTheDocument();
  expect(verify).not.toHaveBeenCalled();
  fireEvent.change(screen.getByLabelText("profile:recovery.code"), {
    target: { value: "second-code" },
  });
  fireEvent.click(screen.getByText("firstRun.continueButton"));
  expect(await screen.findByLabelText("totp.confirm.digit 1")).toHaveValue("");
  expect(confirm).toHaveBeenCalledOnce();
});

it("refreshes sign-in methods on a conflict before displaying the QR", async () => {
  renderFactor(false, false);
  const button = await screen.findByText("profile:totp.sectionTitle");
  get.mockResolvedValueOnce({ hasTotp: false, hasPasskey: true });
  setup.mockRejectedValueOnce({
    isAxiosError: true,
    response: { status: 409, data: { code: "sign_in_factors_changed" } },
  });
  fireEvent.click(button);
  expect(await screen.findByText("passkey.loginButton")).toBeInTheDocument();
  expect(
    screen.queryByText("profile:totp.sectionTitle"),
  ).not.toBeInTheDocument();
  expect(verify).not.toHaveBeenCalled();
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
  verify.mockRejectedValueOnce({ isAxiosError: true });
  fireEvent.click(screen.getByText("totp.confirm.button"));
  expect(
    await screen.findByText("common:errors.serverUnavailableDescription"),
  ).toBeInTheDocument();
  expect(success).not.toHaveBeenCalled();
  expect(screen.queryByText("totp.confirm.button")).not.toBeInTheDocument();
  verify.mockResolvedValueOnce({ user: { username: "member" }, codes: [] });
  await submitCode("654321");
  expect(await screen.findByText("Files")).toBeInTheDocument();
  expect(verify).toHaveBeenLastCalledWith("654321");
  expect(get).toHaveBeenCalledTimes(1);
  expect(confirm).toHaveBeenCalledTimes(1);
});

it("refreshes the available factors after a registration conflict without replaying the credential", async () => {
  usePasskey.mockRejectedValueOnce({
    isAxiosError: true,
    response: { status: 409, data: { code: "sign_in_factors_changed" } },
  });
  renderFactor(false, false);
  const add = await screen.findByText("profile:passkeys.add");
  get.mockResolvedValue({ hasTotp: false, hasPasskey: true });
  fireEvent.click(add);
  expect(await screen.findByText("passkey.loginButton")).toBeInTheDocument();
  expect(
    await screen.findByText("profile:passkeys.errors.factorsChanged"),
  ).toBeInTheDocument();
  expect(usePasskey).toHaveBeenCalledOnce();
  expect(setAuthenticated).not.toHaveBeenCalled();
});

it("keeps the recovery code field open when the backup code is rejected", async () => {
  recover.mockRejectedValueOnce({
    isAxiosError: true,
    response: { status: 403, data: { code: "invalid_recovery_proof" } },
  });
  renderFactor();
  await enterRecoveryCode();
  expect(
    await screen.findByText("profile:recovery.invalid"),
  ).toBeInTheDocument();
  expect(screen.getByLabelText("profile:recovery.code")).toBeInTheDocument();
  expect(confirm).not.toHaveBeenCalled();
});

async function startTotpEnrollment() {
  renderFactor(false, false);
  fireEvent.click(await screen.findByText("profile:totp.sectionTitle"));
  fireEvent.paste(await screen.findByLabelText("totp.confirm.digit 1"), {
    clipboardData: { getData: () => "123456" },
  });
}

it.each([true, false])(
  "replaces a stale QR code with the available sign-in factor (passkey: %s)",
  async (hasPasskey) => {
    await startTotpEnrollment();
    get.mockResolvedValueOnce({ hasPasskey, hasTotp: !hasPasskey });
    verify.mockRejectedValueOnce({
      isAxiosError: true,
      response: { status: 409, data: { code: "sign_in_factors_changed" } },
    });
    fireEvent.click(screen.getByText("totp.confirm.button"));
    expect(
      await screen.findByText("profile:passkeys.errors.factorsChanged"),
    ).toBeInTheDocument();
    expect(screen.queryByText("totp.confirm.button")).not.toBeInTheDocument();
    if (hasPasskey) {
      expect(
        await screen.findByText("passkey.loginButton"),
      ).toBeInTheDocument();
    } else {
      expect(await screen.findByLabelText("twoFactor.digit 1")).toHaveValue("");
    }
    expect(verify).toHaveBeenCalledOnce();
    expect(setAuthenticated).not.toHaveBeenCalled();
  },
);

it.each([true, false])(
  "reloads methods after TOTP is removed in another session (passkey=%s)",
  async (hasPasskey) => {
    renderFactor();
    await screen.findByLabelText("twoFactor.digit 1");
    get.mockResolvedValueOnce({ hasTotp: false, hasPasskey });
    verify.mockRejectedValueOnce({
      isAxiosError: true,
      response: { status: 400, data: { code: "totp_setup_required" } },
    });
    await submitCode();
    expect(
      await screen.findByText(
        hasPasskey ? "passkey.loginButton" : "profile:totp.sectionTitle",
      ),
    ).toBeInTheDocument();
    expect(screen.queryByLabelText("twoFactor.digit 1")).not.toBeInTheDocument();
    expect(cancel).not.toHaveBeenCalled();
    expect(setAuthenticated).not.toHaveBeenCalled();
  },
);

it("allows a new QR code after pending setup expires", async () => {
  await startTotpEnrollment();
  verify.mockRejectedValueOnce({
    isAxiosError: true,
    response: { status: 400, data: { code: "totp_setup_required" } },
  });
  fireEvent.click(screen.getByText("totp.confirm.button"));
  expect(
    await screen.findByText("profile:totp.errors.setupNotInitiated"),
  ).toBeInTheDocument();
  expect(screen.getByText("profile:totp.sectionTitle")).toBeInTheDocument();
  expect(screen.queryByText("totp.confirm.button")).not.toBeInTheDocument();
});
