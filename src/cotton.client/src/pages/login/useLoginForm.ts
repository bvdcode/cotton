import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type FormEvent,
} from "react";
import { useTranslation } from "react-i18next";
import { useLocation, useNavigate, useSearchParams } from "react-router-dom";
import { toast } from "@shared/ui/notifications";
import { useAuth } from "@features/auth";
import { getSafeAuthReturnPath } from "@shared/utils/authReturnPath";
import { readStringProperty } from "@shared/utils/typeGuards";
import { signInAttemptHeader } from "@shared/api/signInFactorApi";
import { authApi } from "@shared/api/authApi";
import { passkeysApi } from "@shared/api/passkeysApi";
import {
  isPasskeySupported,
  serializeAssertionCredential,
  toCredentialRequestOptions,
} from "@shared/passkeys/webauthn";
import {
  hasApiErrorToastBeenDispatched,
  isAxiosError,
} from "@shared/api/httpClient";
import { getUsernameError } from "@shared/validation/username";
import {
  getTotpErrorKey,
  isEmail,
  normalizeTwoFactorCode,
  type ToastSeverity,
} from "./loginUtils";
import {
  getOrCreateDemoCredentials,
  type DemoCredentials,
} from "./demoCredentials";

interface UseLoginFormResult {
  disabled: boolean;
  username: string;
  setUsername: (value: string) => void;
  password: string;
  setPassword: (value: string) => void;
  twoFactorCode: string;
  setTwoFactorCode: (value: string) => void;
  trustDevice: boolean;
  toggleTrustDevice: () => void;
  isUsernameBlurred: boolean;
  markUsernameBlurred: () => void;
  requiresTwoFactor: boolean;
  loading: boolean;
  passkeyLoading: boolean;
  forgotPasswordSending: boolean;
  usernameHasError: boolean;
  handleSubmit: (e: FormEvent) => Promise<void>;
  handlePasskeyLogin: () => Promise<void>;
  handleForgotPassword: () => Promise<void>;
}

interface UseLoginFormOptions {
  disabled?: boolean;
}

export const useLoginForm = ({
  disabled = false,
}: UseLoginFormOptions = {}): UseLoginFormResult => {
  const navigate = useNavigate();
  const location = useLocation();
  const returnPath = getSafeAuthReturnPath(
    readStringProperty(location.state, "from") ?? "/",
  );
  const { t } = useTranslation(["login", "common"]);
  const { setAuthenticated } = useAuth();
  const [searchParams] = useSearchParams();
  const [initialDemoCredentials] = useState<DemoCredentials | null>(() =>
    searchParams.get("demo") === "true"
      ? getOrCreateDemoCredentials(window.sessionStorage)
      : null,
  );

  const [username, setUsername] = useState(
    () => initialDemoCredentials?.username ?? "",
  );
  const [password, setPassword] = useState(
    () => initialDemoCredentials?.password ?? "",
  );
  const [isUsernameBlurred, setIsUsernameBlurred] = useState(false);
  const [trustDevice, setTrustDevice] = useState(false);
  const [requiresTwoFactor, setRequiresTwoFactor] = useState(false);
  const [twoFactorCode, setTwoFactorCode] = useState("");
  const [loading, setLoading] = useState(false);
  const [passkeyLoading, setPasskeyLoading] = useState(false);
  const [forgotPasswordSending, setForgotPasswordSending] = useState(false);
  const autoSubmitTriggeredRef = useRef(false);
  const demoSubmitRef = useRef(false);

  const showToast = useCallback((message: string, severity: ToastSeverity) => {
    const toastId = `login:${severity}:${message}`;

    if (severity === "success") {
      toast.success(message, { toastId });
      return;
    }

    toast.error(message, { toastId });
  }, []);

  const submitLogin = useCallback(async () => {
    if (disabled) return;
    setLoading(true);

    try {
      const trimmedUsername = username.trim();
      const usernameFormatError =
        trimmedUsername.length > 0 && !isEmail(trimmedUsername)
          ? getUsernameError(trimmedUsername)
          : null;

      if (usernameFormatError) {
        showToast(usernameFormatError, "error");
        return;
      }

      if (
        requiresTwoFactor &&
        normalizeTwoFactorCode(twoFactorCode).length < 6
      ) {
        showToast(t("twoFactor.required"), "error");
        return;
      }

      const user = await authApi.login({
        username: trimmedUsername,
        password,
        firstName: initialDemoCredentials?.firstName,
        lastName: initialDemoCredentials?.lastName,
        twoFactorCode: requiresTwoFactor
          ? normalizeTwoFactorCode(twoFactorCode)
          : undefined,
        trustDevice,
      });

      setAuthenticated(true, user);
      navigate(returnPath);
    } catch (e) {
      if (isAxiosError<{ code?: string }>(e)) {
        if (!e.response) {
          showToast(t("common:errors.serverUnavailableDescription"), "error");
          return;
        }
        if (e.response.data?.code === "sign_in_factor_required") {
          const attempt = readStringProperty(
            e.response.headers,
            signInAttemptHeader,
          );
          if (!attempt) {
            showToast(t("twoFactor.expired"), "error");
            return;
          }
          navigate(
            { pathname: "/login/factor", hash: attempt },
            { state: location.state },
          );
          return;
        }
        const errorKey = getTotpErrorKey(e.response);
        if (errorKey) {
          setRequiresTwoFactor(true);
          if (errorKey === "twoFactor.required") {
            setTwoFactorCode("");
          } else {
            showToast(t(errorKey), "error");
          }
          return;
        }

        if (hasApiErrorToastBeenDispatched(e)) {
          return;
        }
      }

      showToast(t("errorMessage"), "error");
    } finally {
      setLoading(false);
    }
  }, [
    requiresTwoFactor,
    twoFactorCode,
    username,
    password,
    trustDevice,
    initialDemoCredentials,
    location.state,
    t,
    showToast,
    setAuthenticated,
    returnPath,
    navigate,
    disabled,
  ]);

  const handleSubmit = useCallback(
    async (e: FormEvent) => {
      e.preventDefault();
      await submitLogin();
    },
    [submitLogin],
  );

  const handlePasskeyLogin = useCallback(async () => {
    if (disabled) return;
    if (!isPasskeySupported()) {
      showToast(t("passkey.errors.notSupported"), "error");
      return;
    }

    setPasskeyLoading(true);
    try {
      const optionsResponse = await passkeysApi.beginAssertion(
        username.trim() || null,
      );
      const credential = await navigator.credentials.get({
        publicKey: toCredentialRequestOptions(optionsResponse.options),
      });

      if (!(credential instanceof PublicKeyCredential)) {
        showToast(t("passkey.errors.cancelled"), "error");
        return;
      }

      const user = await passkeysApi.finishAssertion(
        optionsResponse.requestId,
        trustDevice,
        serializeAssertionCredential(credential),
      );

      setAuthenticated(true, user);
      navigate(returnPath);
    } catch (e) {
      if (isAxiosError(e) && hasApiErrorToastBeenDispatched(e)) {
        return;
      }

      showToast(t("passkey.errors.failed"), "error");
    } finally {
      setPasskeyLoading(false);
    }
  }, [
    username,
    trustDevice,
    t,
    showToast,
    setAuthenticated,
    returnPath,
    navigate,
    disabled,
  ]);

  const handleForgotPassword = useCallback(async () => {
    if (disabled) return;
    const trimmed = username.trim();
    if (!trimmed || !isEmail(trimmed)) {
      showToast(t("forgotPassword.enterEmail"), "error");
      return;
    }

    setForgotPasswordSending(true);
    try {
      await authApi.forgotPassword(trimmed);
      showToast(t("forgotPassword.sent"), "success");
    } catch {
      showToast(t("forgotPassword.sent"), "success");
    } finally {
      setForgotPasswordSending(false);
    }
  }, [username, t, showToast, disabled]);

  useEffect(() => {
    if (disabled || !initialDemoCredentials || demoSubmitRef.current) return;

    demoSubmitRef.current = true;
    const handle = window.setTimeout(() => {
      void submitLogin();
    }, 0);

    return () => {
      window.clearTimeout(handle);
    };
  }, [disabled, initialDemoCredentials, submitLogin]);

  useEffect(() => {
    if (!requiresTwoFactor) {
      autoSubmitTriggeredRef.current = false;
      return;
    }

    const cleanCode = normalizeTwoFactorCode(twoFactorCode);
    if (
      cleanCode.length === 6 &&
      !disabled &&
      !loading &&
      !autoSubmitTriggeredRef.current
    ) {
      autoSubmitTriggeredRef.current = true;

      const timer = setTimeout(() => {
        void submitLogin();
      }, 100);

      return () => clearTimeout(timer);
    }

    if (cleanCode.length < 6) {
      autoSubmitTriggeredRef.current = false;
    }
  }, [twoFactorCode, requiresTwoFactor, disabled, loading, submitLogin]);

  const usernameErrorText = (() => {
    if (requiresTwoFactor) {
      return undefined;
    }

    const trimmedUsername = username.trim();
    if (trimmedUsername.length === 0 || isEmail(trimmedUsername)) {
      return undefined;
    }

    return getUsernameError(trimmedUsername) ?? undefined;
  })();

  const usernameHasError = isUsernameBlurred && Boolean(usernameErrorText);

  const toggleTrustDevice = useCallback(() => {
    setTrustDevice((value) => !value);
  }, []);

  const markUsernameBlurred = useCallback(() => {
    setIsUsernameBlurred(true);
  }, []);

  return {
    disabled,
    username,
    setUsername,
    password,
    setPassword,
    twoFactorCode,
    setTwoFactorCode,
    trustDevice,
    toggleTrustDevice,
    isUsernameBlurred,
    markUsernameBlurred,
    requiresTwoFactor,
    loading,
    passkeyLoading,
    forgotPasswordSending,
    usernameHasError,
    handleSubmit,
    handlePasskeyLogin,
    handleForgotPassword,
  };
};
