import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { ConfirmProvider } from "material-ui-confirm";
import { totpApi } from "@shared/api/totpApi";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import i18n from "../../../i18n";
import ru from "../../../locales/ru.json";
import type { PasskeyCredential } from "../../../shared/api/passkeysApi";
import { PasskeysCard } from "./PasskeysCard";

const passkeysApi = vi.hoisted(() => ({
  list: vi.fn<() => Promise<PasskeyCredential[]>>(),
  beginRegistration: vi.fn(),
  finishRegistration: vi.fn(),
  beginAssertion: vi.fn(),
  finishAssertion: vi.fn(),
  setLabel:
    vi.fn<
      (credentialId: string, label: string | null) => Promise<PasskeyCredential>
    >(),
  delete: vi.fn<(credentialId: string) => Promise<void>>(),
}));

vi.mock("../../../shared/api/passkeysApi", () => ({ passkeysApi }));

vi.mock("../../../shared/passkeys/webauthn", () => ({
  isPasskeySupported: () => true,
  createPasskey: async () => ({ id: "new-credential" }),
  serializeAssertionCredential: () => ({ id: "assertion-credential" }),
  toCredentialRequestOptions: (options: object) => options,
}));

const createCredential = (
  values: Partial<PasskeyCredential> = {},
): PasskeyCredential => ({
  id: "credential-1",
  label: null,
  credentialId: "credential-id",
  transports: ["usb"],
  aaGuid: "00000000-0000-0000-0000-000000000000",
  authenticatorName: null,
  authenticatorKind: "SecurityKey",
  isBackupEligible: false,
  isBackedUp: false,
  createdAt: "2026-07-10T00:00:00Z",
  lastUsedAt: null,
  ...values,
});

const setMobileViewport = (matches: boolean): void => {
  const matchMedia = (query: string): MediaQueryList => ({
    matches,
    media: query,
    onchange: null,
    addListener: () => undefined,
    removeListener: () => undefined,
    addEventListener: () => undefined,
    removeEventListener: () => undefined,
    dispatchEvent: () => true,
  });
  Object.defineProperty(window, "matchMedia", {
    configurable: true,
    writable: true,
    value: vi.fn(matchMedia),
  });
};

const renderExpandedCard = async (totpEnabled = false): Promise<void> => {
  render(
    <ConfirmProvider>
      <PasskeysCard totpEnabled={totpEnabled} username="member" />
    </ConfirmProvider>,
  );
  await waitFor(() => expect(passkeysApi.list).toHaveBeenCalledOnce());

  const heading = screen.getByText(ru.profile.passkeys.title);
  const summary = heading.closest("button");
  if (summary === null) {
    throw new Error("Passkey accordion summary was not rendered as a button.");
  }

  fireEvent.click(summary);
  await waitFor(() =>
    expect(
      screen.queryByText(ru.profile.passkeys.loading),
    ).not.toBeInTheDocument(),
  );
};

beforeEach(async () => {
  vi.resetAllMocks();
  setMobileViewport(false);
  await i18n.changeLanguage("ru");
});

afterEach(async () => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  await i18n.changeLanguage("en");
});

describe("PasskeysCard", () => {
  const proofRequired = {
    isAxiosError: true,
    response: { status: 403, data: { code: "recent_factor_required" } },
  };

  it("verifies the authenticator before starting a single registration", async () => {
    const verify = vi.spyOn(totpApi, "verify").mockResolvedValueOnce();
    passkeysApi.list.mockResolvedValueOnce([]);
    passkeysApi.beginRegistration
      .mockRejectedValueOnce(proofRequired)
      .mockResolvedValueOnce({ requestId: "registration", options: {} });
    passkeysApi.finishRegistration.mockResolvedValueOnce(
      createCredential({ label: "New key" }),
    );
    await renderExpandedCard(true);
    fireEvent.click(screen.getByText(ru.profile.passkeys.add));
    fireEvent.change(
      await screen.findByLabelText(ru.profile.totp.confirm.caption),
      {
        target: { value: "012 345" },
      },
    );
    expect(passkeysApi.beginRegistration).toHaveBeenCalledOnce();
    expect(passkeysApi.finishRegistration).not.toHaveBeenCalled();
    fireEvent.click(
      screen.getByRole("button", { name: ru.profile.totp.confirm.button }),
    );
    expect(await screen.findByText("New key")).toBeInTheDocument();
    expect(verify).toHaveBeenCalledWith("012345");
    expect(passkeysApi.beginRegistration).toHaveBeenCalledTimes(2);
    expect(passkeysApi.finishRegistration).toHaveBeenCalledOnce();
  });

  it("reuses the pending credential when proof expires in the device dialog", async () => {
    const verify = vi.spyOn(totpApi, "verify").mockResolvedValueOnce();
    passkeysApi.list.mockResolvedValueOnce([]);
    passkeysApi.beginRegistration.mockResolvedValueOnce({
      requestId: "registration",
      options: {},
    });
    passkeysApi.finishRegistration
      .mockRejectedValueOnce(proofRequired)
      .mockResolvedValueOnce(createCredential({ label: "New key" }));
    await renderExpandedCard(true);
    fireEvent.click(screen.getByText(ru.profile.passkeys.add));
    fireEvent.change(
      await screen.findByLabelText(ru.profile.totp.confirm.caption),
      { target: { value: "012345" } },
    );
    fireEvent.click(
      screen.getByRole("button", { name: ru.profile.totp.confirm.button }),
    );
    expect(await screen.findByText("New key")).toBeInTheDocument();
    expect(verify).toHaveBeenCalledWith("012345");
    expect(passkeysApi.beginRegistration).toHaveBeenCalledOnce();
    expect(passkeysApi.finishRegistration).toHaveBeenCalledTimes(2);
    const [first, retry] = passkeysApi.finishRegistration.mock.calls;
    expect(retry).toEqual(first);
    expect(retry[2]).toBe(first[2]);
  });

  it("does not offer a code when no authenticator is enrolled", async () => {
    passkeysApi.list.mockResolvedValueOnce([]);
    passkeysApi.beginRegistration.mockRejectedValueOnce(proofRequired);
    await renderExpandedCard();
    fireEvent.click(screen.getByText(ru.profile.passkeys.add));
    expect(
      await screen.findByText(ru.profile.recovery.signIn),
    ).toBeInTheDocument();
    expect(screen.queryByRole("textbox")).not.toBeInTheDocument();
  });

  it("reloads the remaining keys when another deletion wins", async () => {
    const key = createCredential({ label: "Remaining key" });
    passkeysApi.list
      .mockResolvedValueOnce([
        key,
        createCredential({ id: "other", label: "Removed key" }),
      ])
      .mockResolvedValueOnce([key]);
    passkeysApi.delete.mockRejectedValueOnce({
      isAxiosError: true,
      response: { status: 409, data: { code: "sign_in_factors_changed" } },
    });
    await renderExpandedCard();
    fireEvent.click(
      screen.getAllByRole("button", { name: ru.profile.passkeys.delete })[0],
    );
    expect(
      await screen.findByText(ru.profile.passkeys.errors.factorsChanged),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(passkeysApi.list).toHaveBeenCalledTimes(2);
      expect(screen.getByText("Remaining key")).toBeInTheDocument();
      expect(screen.queryByText("Removed key")).not.toBeInTheDocument();
    });
  });

  it("keeps the key when the user cancels verification", async () => {
    passkeysApi.list.mockResolvedValueOnce([
      createCredential({ label: "Existing key" }),
    ]);
    passkeysApi.delete.mockRejectedValueOnce(proofRequired);
    await renderExpandedCard(true);
    fireEvent.click(
      screen.getByRole("button", { name: ru.profile.passkeys.delete }),
    );
    fireEvent.click(
      await screen.findByRole("button", { name: ru.common.actions.cancel }),
    );
    expect(
      await screen.findByRole("button", { name: ru.profile.passkeys.delete }),
    ).toBeEnabled();
    expect(screen.getByText("Existing key")).toBeInTheDocument();
    expect(passkeysApi.delete).toHaveBeenCalledOnce();
  });

  it("uses a passkey to retry a recent-factor action when TOTP is disabled", async () => {
    const key = createCredential({ label: "Existing key" });
    passkeysApi.list.mockResolvedValueOnce([key]);
    passkeysApi.delete.mockRejectedValueOnce(proofRequired).mockResolvedValueOnce();
    passkeysApi.beginAssertion.mockResolvedValueOnce({
      requestId: "assertion",
      options: {},
    });
    passkeysApi.finishAssertion.mockResolvedValueOnce({});
    class TestPublicKeyCredential {
      public readonly id = "assertion-credential";
    }
    vi.stubGlobal("PublicKeyCredential", TestPublicKeyCredential);
    const getCredentials = vi.fn().mockResolvedValueOnce(
      new TestPublicKeyCredential(),
    );
    Object.defineProperty(navigator, "credentials", {
      configurable: true,
      value: { get: getCredentials },
    });

    await renderExpandedCard();
    fireEvent.click(
      screen.getByRole("button", { name: ru.profile.passkeys.delete }),
    );

    await waitFor(() => expect(passkeysApi.delete).toHaveBeenCalledTimes(2));
    expect(passkeysApi.beginAssertion).toHaveBeenCalledWith("member");
    expect(passkeysApi.finishAssertion).toHaveBeenCalledWith(
      "assertion",
      false,
      { id: "assertion-credential" },
    );
    expect(getCredentials).toHaveBeenCalledOnce();
  });

  it("refreshes the passkey list after another registration wins", async () => {
    passkeysApi.list
      .mockResolvedValueOnce([])
      .mockResolvedValueOnce([createCredential({ label: "Other device" })]);
    passkeysApi.beginRegistration.mockResolvedValueOnce({
      requestId: "registration",
      options: {},
    });
    passkeysApi.finishRegistration.mockRejectedValueOnce({
      isAxiosError: true,
      response: { status: 409, data: { code: "sign_in_factors_changed" } },
    });
    await renderExpandedCard();
    fireEvent.click(screen.getByText(ru.profile.passkeys.add));
    expect(
      await screen.findByText(ru.profile.passkeys.errors.factorsChanged),
    ).toBeInTheDocument();
    expect(await screen.findByText("Other device")).toBeInTheDocument();
    expect(passkeysApi.finishRegistration).toHaveBeenCalledOnce();
  });

  it("keeps long labels constrained and renders a localized fallback", async () => {
    const longLabel =
      `Очень длинная пользовательская метка ${"ключ ".repeat(40)}`.trim();
    passkeysApi.list.mockResolvedValue([
      createCredential({ label: longLabel }),
      createCredential({ id: "credential-2" }),
    ]);

    await renderExpandedCard();

    const longTitle = await screen.findByText(longLabel);
    expect(longTitle).toHaveAttribute("title", longLabel);
    expect(longTitle).toHaveStyle({
      overflow: "hidden",
      textOverflow: "ellipsis",
      whiteSpace: "nowrap",
    });
    expect(
      screen.getByText(ru.profile.passkeys.defaultNames.securityKey),
    ).toBeInTheDocument();
    expect(screen.queryByText("Security key")).not.toBeInTheDocument();
    expect(
      screen.getAllByRole("button", {
        name: ru.profile.passkeys.rename.button,
      }),
    ).toHaveLength(2);
    expect(
      screen.getAllByRole("button", { name: ru.profile.passkeys.delete }),
    ).toHaveLength(2);
  });

  it("exposes an accessible form that clears a label on submit", async () => {
    const credential = createCredential({ label: "Рабочий ключ" });
    passkeysApi.list.mockResolvedValue([credential]);
    passkeysApi.setLabel.mockResolvedValue({ ...credential, label: null });

    await renderExpandedCard();
    fireEvent.click(
      await screen.findByRole("button", {
        name: ru.profile.passkeys.rename.button,
      }),
    );

    const dialog = screen.getByRole("dialog", {
      name: ru.profile.passkeys.rename.title,
    });
    const input = screen.getByRole("textbox", {
      name: ru.profile.passkeys.rename.nameLabel,
    });
    expect(dialog).toHaveAccessibleDescription(
      ru.profile.passkeys.rename.description,
    );
    expect(input).toHaveFocus();
    expect(
      screen.getByRole("button", { name: ru.profile.passkeys.rename.save }),
    ).toHaveAttribute("type", "submit");

    fireEvent.change(input, { target: { value: "   " } });
    const form = input.closest("form");
    if (form === null) {
      throw new Error("Passkey rename input is not inside a form.");
    }
    fireEvent.submit(form);

    await waitFor(() =>
      expect(passkeysApi.setLabel).toHaveBeenCalledWith(credential.id, null),
    );
    await waitFor(() =>
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument(),
    );
  });

  it("uses a full-screen rename dialog on mobile", async () => {
    setMobileViewport(true);
    passkeysApi.list.mockResolvedValue([createCredential()]);

    await renderExpandedCard();
    fireEvent.click(
      await screen.findByRole("button", {
        name: ru.profile.passkeys.rename.button,
      }),
    );

    expect(
      screen.getByRole("dialog", { name: ru.profile.passkeys.rename.title }),
    ).toHaveClass("MuiDialog-paperFullScreen");
  });
});
