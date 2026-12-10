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
    requireTwoFactor: enabled,
  }));
  const save = vi
    .spyOn(settingsApi, "setTwoFactorRequirement")
    .mockImplementation(async (value) => {
      enabled = value;
    });
  const client = new QueryClient();

  render(
    <QueryClientProvider client={client}>
      <ConfirmProvider>
        <TwoFactorRequirementSettings />
      </ConfirmProvider>
    </QueryClientProvider>,
  );
  const toggle = await screen.findByRole("switch", {
    name: "authenticationPolicy.requireTwoFactor",
  });

  await waitFor(() => expect(toggle).toBeEnabled());

  fireEvent.click(toggle);
  fireEvent.click(await screen.findByRole("button", { name: "Cancel" }));
  expect(save).not.toHaveBeenCalled();
  expect(toggle).not.toBeChecked();

  fireEvent.click(toggle);
  fireEvent.click(
    await screen.findByRole("button", { name: "settings.actions.save" }),
  );
  await waitFor(() => expect(toggle).toBeChecked());
  expect(save).toHaveBeenCalledExactlyOnceWith(true);

  fireEvent.click(toggle);
  fireEvent.click(
    await screen.findByRole("button", { name: "settings.actions.save" }),
  );
  await waitFor(() => expect(toggle).not.toBeChecked());
  expect(save).toHaveBeenLastCalledWith(false);
});

it("explains why the current session cannot enable the requirement", async () => {
  vi.spyOn(settingsApi, "getPublicInfo").mockResolvedValue({
    canCreateInitialAdmin: false,
    isPublicInstance: false,
    instanceIdHash: "instance",
    product: "Cotton",
    requireTwoFactor: false,
  });
  vi.spyOn(settingsApi, "setTwoFactorRequirement").mockRejectedValue({
    isAxiosError: true,
    response: { status: 403, data: { code: "two_factor_session_required" } },
  });

  render(
    <QueryClientProvider client={new QueryClient()}>
      <ConfirmProvider>
        <TwoFactorRequirementSettings />
      </ConfirmProvider>
    </QueryClientProvider>,
  );
  const toggle = await screen.findByRole("switch");
  await waitFor(() => expect(toggle).toBeEnabled());
  fireEvent.click(toggle);
  fireEvent.click(
    await screen.findByRole("button", { name: "settings.actions.save" }),
  );

  expect(await screen.findByRole("alert")).toHaveTextContent(
    "authenticationPolicy.sessionRequired",
  );
  expect(toggle).not.toBeChecked();
});
