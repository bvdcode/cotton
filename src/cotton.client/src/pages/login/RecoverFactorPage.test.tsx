import { fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { beforeEach, expect, it, vi } from "vitest";
import { RecoverFactorPage } from "./RecoverFactorPage";

const { begin, confirm } = vi.hoisted(() => ({
  begin: vi.fn(async () => ({
    ticket: "first",
    setup: { secretBase32: "TEST", otpAuthUri: "otpauth://totp/test" },
  })),
  confirm: vi.fn(),
}));

vi.mock("@shared/api/recoveryCodesApi", () => ({
  recoveryCodesApi: { begin, confirm },
}));
vi.mock("./components/OidcProviderButtons", () => ({
  OidcProviderButtons: () => null,
}));
vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));

beforeEach(() => {
  vi.resetAllMocks();
  render(
    <MemoryRouter>
      <RecoverFactorPage />
    </MemoryRouter>,
  );
});

async function startSetup() {
  for (const input of screen.getAllByRole("textbox")) {
    fireEvent.change(input, { target: { value: "example" } });
  }
  fireEvent.change(screen.getByLabelText(/passwordLabel/), {
    target: { value: "example" },
  });
  fireEvent.click(screen.getByText("login:firstRun.continueButton"));
  return screen.findByLabelText("totp.confirm.digit 1");
}

it("clears the expired ticket, QR and OTP and accepts a new recovery attempt", async () => {
  const first = await startSetup();
  fireEvent.paste(first, { clipboardData: { getData: () => "123456" } });
  confirm.mockRejectedValueOnce({
    isAxiosError: true,
    response: { status: 409, data: { code: "factor_recovery_expired" } },
  });
  fireEvent.click(screen.getByText("totp.confirm.button"));
  expect(await screen.findByText("recovery.expired")).toBeInTheDocument();
  expect(screen.getByLabelText(/recovery.code/)).toHaveValue("");
  expect(screen.getByLabelText(/passwordLabel/)).toHaveValue("");
  expect(screen.queryByText("totp.confirm.button")).not.toBeInTheDocument();
  expect(await startSetup()).toHaveValue("");
  expect(confirm).toHaveBeenCalledOnce();
});

it("keeps the same QR for a retry after a mistyped OTP", async () => {
  const first = await startSetup();
  fireEvent.paste(first, { clipboardData: { getData: () => "123456" } });
  confirm.mockRejectedValueOnce({
    isAxiosError: true,
    response: { status: 403, data: { code: "invalid_totp" } },
  });
  fireEvent.click(screen.getByText("totp.confirm.button"));
  expect(await screen.findByText("recovery.confirmFailed")).toBeInTheDocument();
  expect(screen.getByLabelText("totp.confirm.digit 1")).toBe(first);
  expect(begin).toHaveBeenCalledOnce();
});
