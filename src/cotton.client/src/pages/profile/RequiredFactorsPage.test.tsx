import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen } from "@testing-library/react";
import { ConfirmProvider } from "material-ui-confirm";
import { MemoryRouter } from "react-router-dom";
import { afterEach, expect, it, vi } from "vitest";
import { AuthContext } from "@features/auth/AuthContext";
import { UserRole, type User } from "@features/auth/types";
import { authApi } from "@shared/api/authApi";
import { passkeysApi } from "@shared/api/passkeysApi";
import i18n from "../../i18n";
import en from "../../locales/en.json";
import { RequiredFactorsPage } from "./RequiredFactorsPage";

vi.mock("@shared/passkeys/webauthn", () => ({
  isPasskeySupported: () => true,
}));

afterEach(() => vi.restoreAllMocks());

async function renderPage(
  cachedTotpEnabled: boolean,
  currentTotpEnabled: boolean,
) {
  await i18n.changeLanguage("en");
  const user: User = {
    id: "member",
    username: "member",
    role: UserRole.User,
    isTotpEnabled: cachedTotpEnabled,
    createdAt: "",
    updatedAt: "",
  };
  const current = { ...user, isTotpEnabled: currentTotpEnabled };
  const setAuthenticated = vi.fn();
  vi.spyOn(authApi, "me").mockResolvedValue(current);
  vi.spyOn(passkeysApi, "list").mockResolvedValue([]);
  render(
    <MemoryRouter>
      <QueryClientProvider client={new QueryClient()}>
        <AuthContext.Provider
          value={{
            user,
            setAuthenticated,
            phase: "authenticated",
            isAuthenticated: true,
            refreshEnabled: true,
            restoreSession: vi.fn(),
            logout: vi.fn(),
          }}
        >
          <ConfirmProvider>
            <RequiredFactorsPage />
          </ConfirmProvider>
        </AuthContext.Provider>
      </QueryClientProvider>
    </MemoryRouter>,
  );

  await screen.findByText(en.profile.totp.sectionTitle);
  return { setAuthenticated, current };
}

it("offers enrollment when another session disabled the cached TOTP factor", async () => {
  const { setAuthenticated, current } = await renderPage(true, false);
  fireEvent.click(screen.getByText(en.profile.totp.sectionTitle));
  expect(
    await screen.findByText(en.profile.totp.setup.button),
  ).toBeInTheDocument();
  expect(
    screen.queryByText(en.profile.totp.disable.button),
  ).not.toBeInTheDocument();
  expect(setAuthenticated).toHaveBeenCalledWith(true, current);
  expect(authApi.me).toHaveBeenCalledOnce();
});

it("offers verification when TOTP is enabled in the refreshed profile", async () => {
  vi.spyOn(passkeysApi, "beginRegistration").mockRejectedValueOnce({
    isAxiosError: true,
    response: { status: 403, data: { code: "recent_factor_required" } },
  });
  await renderPage(false, true);
  fireEvent.click(screen.getByText(en.profile.passkeys.title));
  fireEvent.click(await screen.findByText(en.profile.passkeys.add));
  expect(
    await screen.findByLabelText(en.profile.totp.confirm.caption),
  ).toBeInTheDocument();
  expect(
    screen.queryByText(en.profile.recovery.signIn),
  ).not.toBeInTheDocument();
});
