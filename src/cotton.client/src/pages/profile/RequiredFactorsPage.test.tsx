import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, expect, it, vi } from "vitest";
import { AuthContext } from "@features/auth/AuthContext";
import { UserRole, type User } from "@features/auth/types";
import { authApi } from "@shared/api/authApi";
import { passkeysApi } from "@shared/api/passkeysApi";
import i18n from "../../i18n";
import en from "../../locales/en.json";
import { RequiredFactorsPage } from "./RequiredFactorsPage";

afterEach(() => vi.restoreAllMocks());

it("offers enrollment when another session disabled the cached TOTP factor", async () => {
  await i18n.changeLanguage("en");
  const user: User = {
    id: "member",
    username: "member",
    role: UserRole.User,
    isTotpEnabled: true,
    createdAt: "",
    updatedAt: "",
  };
  const current = { ...user, isTotpEnabled: false };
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
          <RequiredFactorsPage />
        </AuthContext.Provider>
      </QueryClientProvider>
    </MemoryRouter>,
  );

  fireEvent.click(await screen.findByText(en.profile.totp.sectionTitle));
  expect(
    await screen.findByText(en.profile.totp.setup.button),
  ).toBeInTheDocument();
  expect(
    screen.queryByText(en.profile.totp.disable.button),
  ).not.toBeInTheDocument();
  expect(setAuthenticated).toHaveBeenCalledWith(true, current);
  expect(authApi.me).toHaveBeenCalledOnce();
});
