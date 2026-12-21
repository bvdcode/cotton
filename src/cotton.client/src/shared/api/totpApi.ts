import { httpClient } from "./httpClient";

export interface TotpSetup {
  secretBase32: string;
  otpAuthUri: string;
}

export interface ConfirmTotpRequest {
  twoFactorCode: string;
}

export interface DisableTotpRequest {
  password: string;
}

export const totpApi = {
  verify: async (twoFactorCode: string): Promise<void> => {
    await httpClient.post("auth/totp/verify", { twoFactorCode });
  },

  setup: async (): Promise<TotpSetup> => {
    const response = await httpClient.post<TotpSetup>("auth/totp/setup", {});
    return response.data;
  },

  confirm: async (twoFactorCode: string): Promise<string[]> => {
    const request: ConfirmTotpRequest = { twoFactorCode };
    const { data } = await httpClient.post<string[] | null>(
      "auth/totp/confirm",
      request,
    );
    return Array.isArray(data) ? data : [];
  },

  disable: async (password: string): Promise<void> => {
    const request: DisableTotpRequest = { password };
    await httpClient.delete("auth/totp/disable", { data: request });
  },
};
