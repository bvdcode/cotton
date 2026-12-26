import { describe, expect, it } from "vitest";
import { getTotpErrorKey, isEmail, normalizeTwoFactorCode } from "./loginUtils";

describe("loginUtils", () => {
  it("normalizes two-factor codes to six digits", () => {
    expect(normalizeTwoFactorCode("12 3a45-678")).toBe("123456");
  });

  it("validates email-shaped usernames", () => {
    expect(isEmail(" user@example.com ")).toBe(true);
    expect(isEmail("user")).toBe(false);
    expect(isEmail("user@example")).toBe(false);
  });

  it.each([
    ["totp_required", "twoFactor.required"],
    ["invalid_totp", "twoFactor.invalid"],
    ["totp_locked", "twoFactor.locked"],
    ["forbidden", null],
  ])("maps the 403 error code %s", (code, key) => {
    expect(getTotpErrorKey({ status: 403, data: { code } })).toBe(key);
  });

  it("ignores unrelated errors", () => {
    expect(
      getTotpErrorKey({ status: 401, data: { code: "totp_required" } }),
    ).toBeNull();
    expect(getTotpErrorKey()).toBeNull();
  });
});
