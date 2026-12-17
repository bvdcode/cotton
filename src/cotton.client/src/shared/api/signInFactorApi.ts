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

export const signInAttemptHeader = "x-cotton-sign-in-attempt";

export function createSignInFactorApi(fragment: string) {
  const attemptId = /^[a-f0-9]{32}$/.test(fragment) ? fragment : "";
  const headers = { [signInAttemptHeader]: attemptId };
  async function finish(path: string, body: object) {
    const url = endpoint + path;
    const { data } = await httpClient.post<object>(url, body, { headers });
    const session = parseValidated(url, data, authSessionResponseSchema);
    setAccessToken(session.accessToken);
    return {
      user: mapUserResponse(session.user),
      codes: session.recoveryCodes ?? [],
    };
  }

  return {
    attemptId,
    cancel: () => httpClient.delete(endpoint, { headers }),
    get: async () =>
      (await httpClient.get<Challenge>(endpoint, { headers })).data,
    setup: async () =>
      (
        await httpClient.post<TotpSetup>(endpoint + "/totp/setup", undefined, {
          headers,
        })
      ).data,
    verify: (twoFactorCode: string) =>
      finish("/totp/verify", { twoFactorCode: twoFactorCode.trim() }),
    recover: async (code: string) =>
      (
        await httpClient.post<RecoverySetup>(
          endpoint + "/recover",
          JSON.stringify(code.trim()),
          {
            headers: { ...headers, "Content-Type": "application/json" },
          },
        )
      ).data,
    usePasskey: async (enroll: boolean) => {
      if (enroll) {
        const { data } = await httpClient.post<
          Options<PublicKeyCredentialCreationOptionsJson>
        >(endpoint + "/passkey/setup", undefined, { headers });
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
      >(endpoint + "/passkey/options", undefined, { headers });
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
}
