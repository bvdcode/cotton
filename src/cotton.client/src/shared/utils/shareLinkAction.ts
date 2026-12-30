export interface ShareLinkActionArgs {
  title: string;
  text: string;
  url: string;
}

export type SystemShareOutcome = "shared" | "aborted" | "unavailable";

export type ShareLinkActionOutcome =
  | { kind: "shared" }
  | { kind: "copied" }
  | { kind: "aborted" }
  | { kind: "error"; error: "copyFailed" };

function isAbortError<T>(error: T): boolean {
  return error instanceof Error && error.name === "AbortError";
}

export const canOpenSystemShare = (): boolean =>
  typeof navigator !== "undefined" && typeof navigator.share === "function";

export async function openSystemShare(
  args: ShareLinkActionArgs,
): Promise<SystemShareOutcome> {
  if (!canOpenSystemShare()) {
    return "unavailable";
  }
  try {
    await navigator.share(args);
    return "shared";
  } catch (error) {
    return isAbortError(error) ? "aborted" : "unavailable";
  }
}

export async function copyShareLink(url: string): Promise<boolean> {
  try {
    await navigator.clipboard.writeText(url);
    return true;
  } catch {
    return false;
  }
}

/**
 * Tries to share a link via the Web Share API (if available) and falls back to copying
 * the URL to clipboard.
 *
 * Clipboard fallback always copies URL only (no extra lines), to keep behavior consistent
 * and predictable across the app.
 */
export async function shareLinkAction(
  args: ShareLinkActionArgs,
): Promise<ShareLinkActionOutcome> {
  const outcome = await openSystemShare(args);
  switch (outcome) {
    case "shared":
    case "aborted":
      return { kind: outcome };
    case "unavailable":
      return (await copyShareLink(args.url))
        ? { kind: "copied" }
        : { kind: "error", error: "copyFailed" };
  }
}
