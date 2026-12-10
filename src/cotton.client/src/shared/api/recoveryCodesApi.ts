import { httpClient, isAxiosError } from "./httpClient";
import type { TotpSetup } from "./totpApi";

export interface RecoverySetup {
  ticket: string;
  setup: TotpSetup;
}

export const needsRecentFactor = <T>(error: T) =>
  isAxiosError<{ code?: string }>(error) &&
  error.response?.data?.code === "recent_factor_required";

export const recoveryCodesApi = {
  replace: async () =>
    (await httpClient.post<string[]>("auth/recovery-codes")).data,
  begin: async (username: string, password: string, recoveryCode: string) =>
    (
      await httpClient.post<RecoverySetup>("auth/recovery-codes/setup", {
        username: username.trim(),
        password,
        recoveryCode: recoveryCode.trim(),
      })
    ).data,
  confirm: async (ticket: string, twoFactorCode: string) => {
    await httpClient.post("auth/recovery-codes/confirm", {
      ticket,
      twoFactorCode: twoFactorCode.trim(),
    });
  },
};
