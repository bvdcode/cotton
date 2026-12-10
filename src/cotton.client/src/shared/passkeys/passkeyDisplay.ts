import type {
  PasskeyAuthenticatorKind,
  PasskeyCredential,
} from "../api/passkeysApi";

export type PasskeyDefaultNames = Record<PasskeyAuthenticatorKind, string>;

export const resolvePasskeyDisplayName = (
  credential: PasskeyCredential,
  defaultNames: PasskeyDefaultNames,
): string => {
  return (
    credential.label?.trim() ||
    credential.authenticatorName?.trim() ||
    defaultNames[credential.authenticatorKind]
  );
};

const passkeyCancellationErrorNames = new Set([
  "AbortError",
  "NotAllowedError",
]);

export const isPasskeyCreationCancelled = <T>(error: T): boolean => {
  return (
    typeof DOMException !== "undefined" &&
    error instanceof DOMException &&
    passkeyCancellationErrorNames.has(error.name)
  );
};

export const formatPasskeyDateTime = (iso: string): string => {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) {
    return iso;
  }

  return new Intl.DateTimeFormat(undefined, {
    year: "numeric",
    month: "short",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
  }).format(date);
};
