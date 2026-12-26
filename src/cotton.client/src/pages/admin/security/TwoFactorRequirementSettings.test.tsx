import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { ConfirmProvider } from "material-ui-confirm";
import { afterEach, expect, it, vi } from "vitest";
import { settingsApi } from "../../../shared/api/settingsApi";
import { useServerInfoStore } from "../../../shared/store/serverInfoStore";
import { TwoFactorRequirementSettings } from "./TwoFactorRequirementSettings";

vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));

afterEach(() => {
  useServerInfoStore.getState().reset();
  vi.restoreAllMocks();
});

it("changes the requirement only after confirmation and reads back the saved value", async () => {
  let enabled = false;
  vi.spyOn(settingsApi, "getPublicInfo").mockImplementation(async () => ({
    canCreateInitialAdmin: false,
    isPublicInstance: false,
    instanceIdHash: "instance",
    product: "Cotton",
    exemptOpenIdFromTwoFactor: false,
    requireTwoFactor: enabled,
  }));
  const save = vi
    .spyOn(settingsApi, "setTwoFactorRequirement")
    .mockImplementation(async (value) => {
      enabled = value.enabled;
    });
  const client = new QueryClient();

  render(
    <QueryClientProvider client={client}>
      <ConfirmProvider>
        <TwoFactorRequirementSettings />
      </ConfirmProvider>
    </QueryClientProvider>,
  );
  const toggle = await screen.findByRole("combobox", {
    name: "authenticationPolicy.requireTwoFactor",
  });

  await waitFor(() =>
    expect(toggle).not.toHaveAttribute("aria-disabled", "true"),
  );
  fireEvent.mouseDown(toggle);
  fireEvent.click(
    await screen.findByRole("option", {
      name: "authenticationPolicy.required",
    }),
  );
  fireEvent.click(await screen.findByRole("button", { name: "Cancel" }));
  expect(save).not.toHaveBeenCalled();
  expect(toggle).toHaveTextContent("authenticationPolicy.off");

  await waitFor(() =>
    expect(toggle).not.toHaveAttribute("aria-disabled", "true"),
  );
  fireEvent.mouseDown(toggle);
  fireEvent.click(
    await screen.findByRole("option", {
      name: "authenticationPolicy.required",
    }),
  );
  fireEvent.click(
    await screen.findByRole("button", { name: "settings.actions.save" }),
  );
  await waitFor(() =>
    expect(toggle).toHaveTextContent("authenticationPolicy.required"),
  );
  expect(save).toHaveBeenCalledTimes(1);
  expect(save.mock.calls[0][0]).toEqual({
    enabled: true,
    exemptOpenIdFromTwoFactor: false,
  });

  await waitFor(() =>
    expect(toggle).not.toHaveAttribute("aria-disabled", "true"),
  );
  fireEvent.mouseDown(toggle);
  fireEvent.click(
    await screen.findByRole("option", { name: "authenticationPolicy.off" }),
  );
  fireEvent.click(
    await screen.findByRole("button", { name: "settings.actions.save" }),
  );
  await waitFor(() =>
    expect(toggle).toHaveTextContent("authenticationPolicy.off"),
  );
  expect(save.mock.lastCall?.[0]).toEqual({
    enabled: false,
    exemptOpenIdFromTwoFactor: false,
  });
});

it.each([
  [403, "two_factor_session_required", "authenticationPolicy.sessionRequired"],
  [400, "two_factor_https_required", "authenticationPolicy.httpsRequired"],
  [500, "unexpected", "settings.errors.saveFailed"],
] as const)("explains why saving failed (%s)", async (status, code, message) => {
  vi.spyOn(settingsApi, "getPublicInfo").mockResolvedValue({
    canCreateInitialAdmin: false,
    isPublicInstance: false,
    instanceIdHash: "instance",
    product: "Cotton",
    exemptOpenIdFromTwoFactor: false,
    requireTwoFactor: false,
  });
  vi.spyOn(settingsApi, "setTwoFactorRequirement").mockRejectedValue({
    isAxiosError: true,
    response: { status, data: { code } },
  });

  render(
    <QueryClientProvider client={new QueryClient()}>
      <ConfirmProvider>
        <TwoFactorRequirementSettings />
      </ConfirmProvider>
    </QueryClientProvider>,
  );
  const toggle = await screen.findByRole("combobox");
  await waitFor(() =>
    expect(toggle).not.toHaveAttribute("aria-disabled", "true"),
  );
  fireEvent.mouseDown(toggle);
  fireEvent.click(
    await screen.findByRole("option", {
      name: "authenticationPolicy.required",
    }),
  );
  fireEvent.click(
    await screen.findByRole("button", { name: "settings.actions.save" }),
  );

  expect(await screen.findByRole("alert")).toHaveTextContent(message);
  expect(toggle).toHaveTextContent("authenticationPolicy.off");
});
