import { z } from "zod";
import { getValidated, httpClient } from "./httpClient";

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

const route = "settings/authentication-policy";

export const authenticationPolicyApi = {
  get: () => getValidated(route, policySchema),
  set: async (mode: AuthenticationPolicyMode) => {
    await httpClient.patch(route, mode, {
      headers: { "Content-Type": "application/json" },
    });
  },
};
