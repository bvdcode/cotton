import { z } from "zod";
import { getValidated, httpClient, isAxiosError } from "./httpClient";

export const authenticationPolicyModes = {
  optional: 0,
  twoFactor: 1,
  hardwareKey: 2,
} as const;

const modeSchema = z.union([
  z.literal(authenticationPolicyModes.optional),
  z.literal(authenticationPolicyModes.twoFactor),
  z.literal(authenticationPolicyModes.hardwareKey),
]);

const policySchema = z.object({
  mode: modeSchema,
  hardwareKeyConfigured: z.boolean(),
});

export type AuthenticationPolicyMode = z.infer<typeof modeSchema>;
export type AuthenticationPolicy = z.infer<typeof policySchema>;

const enrollmentErrorSchema = z.object({
  code: z.enum([
    "hardware_key_configuration_required",
    "hardware_key_enrollment_required",
    "mfa_enrollment_required",
  ]),
});

export const getAuthenticationPolicyError = (error: Error | null) => {
  if (!isAxiosError(error)) {
    return null;
  }
  const result = enrollmentErrorSchema.safeParse(error.response?.data);
  return result.success ? result.data.code : null;
};

const route = "settings/authentication-policy";

export const authenticationPolicyApi = {
  get: () => getValidated(route, policySchema),
  set: async (mode: AuthenticationPolicyMode) => {
    await httpClient.patch(route, mode, {
      headers: { "Content-Type": "application/json" },
    });
  },
};
