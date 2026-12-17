export type ToastSeverity = "error" | "success";

export function normalizeTwoFactorCode(value: string): string {
  return value.replace(/\D/g, "").slice(0, 6);
}

export function isEmail(value: string): boolean {
  return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value.trim());
}

export function getTotpErrorKey(response?: {
  status: number;
  data?: { code?: string };
}) {
  if (response?.status !== 403) {
    return null;
  }

  switch (response.data?.code) {
    case "totp_required":
      return "twoFactor.required";
    case "invalid_totp":
      return "twoFactor.invalid";
    case "totp_locked":
      return "twoFactor.locked";
    default:
      return null;
  }
}
