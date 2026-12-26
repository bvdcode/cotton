import { isAxiosError } from "../api/httpClient";

interface ChunkNetworkRetryOptions<T> {
  operation: () => Promise<T>;
  networkFailures: number;
  signal: AbortSignal;
  failureMessage: string;
  onRetryReady?: () => void;
}

interface ChunkNetworkRetryResult<T> {
  value: T;
  networkFailures: number;
}

const getRetryDelayMs = (networkFailures: number): number =>
  Math.min(5000, 250 * 2 ** Math.min(Math.max(0, networkFailures - 1), 4));

export const isConnectionInterruption = (error: Error): boolean => {
  if (!isAxiosError(error)) {
    return false;
  }

  if (error.response) {
    switch (error.response.status) {
      case 408:
      case 502:
      case 503:
      case 504:
        return true;
      default:
        return false;
    }
  }

  const code = (error.code ?? "").toUpperCase();
  if (code === "ERR_CANCELED") {
    return false;
  }

  return (
    code === "ERR_NETWORK" ||
    code === "ECONNABORTED" ||
    code === "ETIMEDOUT" ||
    code === "ERR_NETWORK_CHANGED" ||
    Boolean(error.request)
  );
};

const waitForDelay = (
  milliseconds: number,
  signal: AbortSignal,
): Promise<void> =>
  new Promise<void>((resolve, reject) => {
    if (signal.aborted) {
      reject(new Error("Upload was cancelled."));
      return;
    }

    const timeoutId = globalThis.setTimeout(() => {
      signal.removeEventListener("abort", onAbort);
      resolve();
    }, milliseconds);
    const onAbort = () => {
      globalThis.clearTimeout(timeoutId);
      reject(new Error("Upload was cancelled."));
    };

    signal.addEventListener("abort", onAbort, { once: true });
  });

const waitForBrowserOnline = (signal: AbortSignal): Promise<void> =>
  new Promise<void>((resolve, reject) => {
    if (signal.aborted) {
      reject(new Error("Upload was cancelled."));
      return;
    }

    if (
      typeof navigator === "undefined" ||
      typeof window === "undefined" ||
      navigator.onLine
    ) {
      resolve();
      return;
    }

    const onOnline = () => {
      signal.removeEventListener("abort", onAbort);
      resolve();
    };
    const onAbort = () => {
      window.removeEventListener("online", onOnline);
      reject(new Error("Upload was cancelled."));
    };

    window.addEventListener("online", onOnline, { once: true });
    signal.addEventListener("abort", onAbort, { once: true });
  });

export const waitForChunkRetry = async (
  networkFailures: number,
  signal: AbortSignal,
): Promise<void> => {
  await waitForDelay(getRetryDelayMs(networkFailures), signal);
  await waitForBrowserOnline(signal);
};

export const executeWithChunkNetworkRetries = async <T>(
  options: ChunkNetworkRetryOptions<T>,
): Promise<ChunkNetworkRetryResult<T>> => {
  let networkFailures = options.networkFailures;

  while (true) {
    try {
      return {
        value: await options.operation(),
        networkFailures,
      };
    } catch (error) {
      const failure =
        error instanceof Error ? error : new Error(options.failureMessage);
      if (!isConnectionInterruption(failure)) {
        throw failure;
      }

      networkFailures += 1;
      await waitForChunkRetry(networkFailures, options.signal);
      options.onRetryReady?.();
    }
  }
};
