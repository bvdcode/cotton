import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { AxiosError, AxiosHeaders } from "axios";
import { expect, it, vi } from "vitest";
import { authenticationPolicyApi } from "../../../shared/api/authenticationPolicyApi";
import { AuthenticationPolicySettings } from "./AuthenticationPolicySettings";

vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));

vi.mock(
  "../../../shared/api/authenticationPolicyApi",
  async (importOriginal) => {
    const actual =
      await importOriginal<
        typeof import("../../../shared/api/authenticationPolicyApi")
      >();
    return {
      ...actual,
      authenticationPolicyApi: {
        get: vi.fn<typeof actual.authenticationPolicyApi.get>(),
        set: vi.fn<typeof actual.authenticationPolicyApi.set>(),
      },
    };
  },
);

it("requires two-factor authentication before hardware and clears hardware when two-factor is turned off", async () => {
  vi.mocked(authenticationPolicyApi.get).mockResolvedValue({
    mode: 0,
    hardwareKeyConfigured: true,
  });
  vi.mocked(authenticationPolicyApi.set).mockResolvedValue(undefined);
  render(
    <QueryClientProvider client={new QueryClient()}>
      <AuthenticationPolicySettings />
    </QueryClientProvider>,
  );

  const twoFactor = screen.getByRole("checkbox", {
    name: "authenticationPolicy.requireTwoFactor",
  });
  const hardware = screen.getByRole("checkbox", {
    name: "authenticationPolicy.requireHardwareKey",
  });
  const save = screen.getByRole("button", { name: "settings.actions.save" });
  await waitFor(() => expect(twoFactor).toBeEnabled());
  expect(hardware).toBeDisabled();
  fireEvent.click(twoFactor);
  expect(hardware).toBeEnabled();
  fireEvent.click(hardware);
  fireEvent.click(save);
  await waitFor(() =>
    expect(vi.mocked(authenticationPolicyApi.set).mock.lastCall?.[0]).toBe(2),
  );
  await waitFor(() => expect(twoFactor).toBeEnabled());

  fireEvent.click(twoFactor);
  expect(hardware).not.toBeChecked();
  expect(hardware).toBeDisabled();
  fireEvent.click(save);
  await waitFor(() =>
    expect(vi.mocked(authenticationPolicyApi.set).mock.lastCall?.[0]).toBe(0),
  );
});

it("translates a policy enrollment error using its code", async () => {
  vi.mocked(authenticationPolicyApi.get).mockResolvedValue({
    mode: 0,
    hardwareKeyConfigured: true,
  });
  const error = new AxiosError();
  error.response = {
    status: 400,
    statusText: "Bad Request",
    data: { code: "mfa_enrollment_required", detail: "Server validation text" },
    headers: {},
    config: { headers: new AxiosHeaders() },
  };
  vi.mocked(authenticationPolicyApi.set).mockRejectedValue(error);

  render(
    <QueryClientProvider client={new QueryClient()}>
      <AuthenticationPolicySettings />
    </QueryClientProvider>,
  );
  const twoFactor = screen.getByRole("checkbox", {
    name: "authenticationPolicy.requireTwoFactor",
  });
  await waitFor(() => expect(twoFactor).toBeEnabled());
  fireEvent.click(twoFactor);
  fireEvent.click(
    screen.getByRole("button", { name: "settings.actions.save" }),
  );
  expect(
    await screen.findByText(
      "authenticationPolicy.errors.mfa_enrollment_required",
    ),
  ).toBeInTheDocument();
  expect(screen.queryByText("Server validation text")).not.toBeInTheDocument();
});
