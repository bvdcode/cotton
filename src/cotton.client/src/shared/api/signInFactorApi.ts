import { httpClient, parseValidated, setAccessToken } from "./httpClient";
import { authSessionResponseSchema, mapUserResponse } from "./authSession";
import type { RecoverySetup } from "./recoveryCodesApi";
import type { TotpSetup } from "./totpApi";
import {
  serializeAssertionCredential,
  serializeAttestationCredential,
  toCredentialCreationOptions,
  toCredentialRequestOptions,
} from "../passkeys/webauthn";
import type {
  PublicKeyCredentialCreationOptionsJson,
  PublicKeyCredentialRequestOptionsJson,
} from "../passkeys/webauthn";

const endpoint = "auth/login/factor";
interface Challenge {
  username: string;
  returnUrl: string;
  hasTotp: boolean;
  hasPasskey: boolean;
}
type Options<T> = { requestId: string; options: T };

async function finish(path: string, body: object) {
  const url = endpoint + path;
  const { data } = await httpClient.post<object>(url, body);
  const session = parseValidated(url, data, authSessionResponseSchema);
  setAccessToken(session.accessToken);
  return {
    user: mapUserResponse(session.user),
    codes: session.recoveryCodes ?? [],
  };
}

export const signInFactorApi = {
  cancel: () => httpClient.delete(endpoint),
  get: async () => (await httpClient.get<Challenge>(endpoint)).data,
  setup: async () =>
    (await httpClient.post<TotpSetup>(endpoint + "/totp/setup")).data,
  verify: (twoFactorCode: string) =>
    finish("/totp/verify", { twoFactorCode: twoFactorCode.trim() }),
  recover: async (code: string) =>
    (
      await httpClient.post<RecoverySetup>(
        endpoint + "/recover",
        JSON.stringify(code.trim()),
        {
          headers: { "Content-Type": "application/json" },
        },
      )
    ).data,
  usePasskey: async (enroll: boolean) => {
    if (enroll) {
      const { data } = await httpClient.post<
        Options<PublicKeyCredentialCreationOptionsJson>
      >(endpoint + "/passkey/setup");
      const credential = await navigator.credentials.create({
        publicKey: toCredentialCreationOptions(data.options),
      });
      if (!(credential instanceof PublicKeyCredential)) {
        throw new Error("Passkey creation cancelled");
      }
      return finish("/passkey/register", {
        requestId: data.requestId,
        credential: serializeAttestationCredential(credential),
      });
    }
    const { data } = await httpClient.post<
      Options<PublicKeyCredentialRequestOptionsJson>
    >(endpoint + "/passkey/options");
    const credential = await navigator.credentials.get({
      publicKey: toCredentialRequestOptions(data.options),
    });
    if (!(credential instanceof PublicKeyCredential)) {
      throw new Error("Passkey assertion cancelled");
    }
    return finish("/passkey/verify", {
      requestId: data.requestId,
      credential: serializeAssertionCredential(credential),
    });
  },
};
