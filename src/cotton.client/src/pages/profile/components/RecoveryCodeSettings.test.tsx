import { fireEvent, render, screen } from "@testing-library/react";
import { ConfirmProvider } from "material-ui-confirm";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { recoveryCodesApi } from "@shared/api/recoveryCodesApi";
import { totpApi } from "@shared/api/totpApi";
import i18n from "../../../i18n";
import en from "../../../locales/en.json";
import { RecoveryCodeSettings } from "./RecoveryCodeSettings";

beforeEach(async () => {
  await i18n.changeLanguage("en");
});

afterEach(() => {
  vi.restoreAllMocks();
});

async function requestReplacement() {
  const replace = vi.spyOn(recoveryCodesApi, "replace").mockRejectedValueOnce({
    isAxiosError: true,
    response: { status: 403, data: { code: "recent_factor_required" } },
  });
  render(
    <ConfirmProvider>
      <RecoveryCodeSettings totpEnabled username="member" />
    </ConfirmProvider>,
  );
  fireEvent.click(
    screen.getByRole("button", { name: en.profile.recovery.replace }),
  );
  fireEvent.click(await screen.findByRole("button", { name: "Ok" }));
  const field = await screen.findByLabelText(en.profile.totp.confirm.caption);
  fireEvent.change(field, { target: { value: "123456" } });
  return replace;
}

it("retries only after successful verification and shows the new codes", async () => {
  const verify = vi.spyOn(totpApi, "verify").mockResolvedValueOnce();
  const replace = await requestReplacement();
  replace.mockResolvedValueOnce(["new-code"]);
  fireEvent.click(
    screen.getByRole("button", { name: en.profile.totp.confirm.button }),
  );
  expect(await screen.findByDisplayValue("new-code")).toBeInTheDocument();
  expect(verify).toHaveBeenCalledOnce();
  expect(replace).toHaveBeenCalledTimes(2);
});

it.each([
  ["invalid_totp", en.login.twoFactor.invalid],
  ["totp_locked", en.login.twoFactor.locked],
])("keeps existing codes on %s", async (code, message) => {
  vi.spyOn(totpApi, "verify").mockRejectedValueOnce({
    isAxiosError: true,
    response: { status: 403, data: { code } },
  });
  const replace = await requestReplacement();
  fireEvent.click(
    screen.getByRole("button", { name: en.profile.totp.confirm.button }),
  );
  expect(await screen.findByText(message)).toBeInTheDocument();
  expect(replace).toHaveBeenCalledOnce();
});

it("cancels without verifying or repeating the request", async () => {
  const verify = vi.spyOn(totpApi, "verify");
  const replace = await requestReplacement();
  fireEvent.click(
    screen.getByRole("button", { name: en.common.actions.cancel }),
  );
  expect(
    await screen.findByRole("button", { name: en.profile.recovery.replace }),
  ).toBeEnabled();
  expect(verify).not.toHaveBeenCalled();
  expect(replace).toHaveBeenCalledOnce();
});
