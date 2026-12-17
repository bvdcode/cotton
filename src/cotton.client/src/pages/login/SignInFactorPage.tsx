import { Alert, Button, Stack, TextField } from "@mui/material";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { useLocation, useNavigate } from "react-router-dom";
import { useTranslation } from "react-i18next";
import { useAuth } from "@features/auth";
import { isAxiosError } from "@shared/api/httpClient";
import { signInFactorApi } from "@shared/api/signInFactorApi";
import { recoveryCodesApi } from "@shared/api/recoveryCodesApi";
import type { TotpSetup } from "@shared/api/totpApi";
import { isPasskeySupported } from "@shared/passkeys/webauthn";
import { AuthActionShell } from "@shared/ui/AuthActionShell";
import { toast } from "@shared/ui/notifications";
import { readStringProperty } from "@shared/utils/typeGuards";
import { TotpSetupForm } from "../profile/components/TotpSetupForm";
import { RecoveryCodesDialog } from "../profile/components/RecoveryCodesDialog";
import { TwoFactorFields } from "./components/TwoFactorFields";

const factorQueryKey = ["pending-sign-in-factor"];

export function SignInFactorPage() {
  const { t } = useTranslation(["login", "profile", "common"]);
  const { setAuthenticated } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const queryClient = useQueryClient();
  const { data, isError } = useQuery({
    queryKey: factorQueryKey,
    queryFn: signInFactorApi.get,
    retry: false,
    gcTime: 0,
  });
  const [setup, setSetup] = useState<TotpSetup | null>(null);
  const [code, setCode] = useState("");
  const [recovering, setRecovering] = useState(false);
  const [recoveryCode, setRecoveryCode] = useState("");
  const [ticket, setTicket] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [codes, setCodes] = useState<string[]>([]);
  const enroll = data !== undefined && !data.hasTotp && !data.hasPasskey;
  const returnToLogin = () =>
    navigate("/login", { replace: true, state: location.state });
  const proceed = () =>
    navigate(
      readStringProperty(location.state, "from") ?? data?.returnUrl ?? "/",
      { replace: true },
    );
  const run = async (
    action: () => Promise<void>,
    failure = t("profile:recovery.confirmFailed"),
  ) => {
    if (busy) {
      return;
    }
    setError("");
    setBusy(true);
    try {
      await action();
    } catch {
      setError(failure);
    } finally {
      setBusy(false);
    }
  };
  const accept = (
    response: Awaited<ReturnType<typeof signInFactorApi.verify>>,
  ) => {
    setAuthenticated(true, response.user);
    if (response.codes.length) {
      setCodes(response.codes);
    } else {
      proceed();
    }
  };
  const verify = async () => {
    if (!ticket) {
      accept(await signInFactorApi.verify(code));
      return;
    }
    await recoveryCodesApi.confirm(ticket, code);
    queryClient.setQueryData<typeof data>(factorQueryKey, (current) =>
      current && { ...current, hasTotp: true },
    );
    setTicket("");
    setSetup(null);
    setRecovering(false);
    setCode("");
    try {
      accept(await signInFactorApi.verify(code));
    } catch (failure) {
      if (
        isAxiosError<{ code?: string }>(failure) &&
        failure.response?.data?.code === "sign_in_factor_expired"
      ) {
        toast.success(t("profile:recovery.updatedSignInAgain"));
        returnToLogin();
        return;
      }
      setError(t("errorMessage"));
    }
  };
  return (
    <AuthActionShell
      title={t(enroll ? "twoFactor.setupTitle" : "twoFactor.verifyTitle")}
      logoAlt="Cotton"
    >
      <Stack sx={{ mt: 2 }} spacing={2}>
        {(error || isError) && (
          <Alert severity="error">
            {error || t("profile:recovery.failed")}
          </Alert>
        )}
        {data && (
          <>
            {setup ? (
              <TotpSetupForm
                totpSetup={setup}
                totpCode={code}
                onTotpCodeChange={setCode}
                totpConfirmLoading={busy}
                onConfirm={() => void run(verify)}
                onCopySecret={() =>
                  void run(() =>
                    navigator.clipboard.writeText(setup.secretBase32),
                  )
                }
              />
            ) : recovering ? (
              <>
                <TextField
                  label={t("profile:recovery.code")}
                  slotProps={{
                    inputLabel: {
                      sx: { "&.Mui-focused": { color: "text.primary" } },
                    },
                  }}
                  value={recoveryCode}
                  onChange={(e) => setRecoveryCode(e.target.value)}
                />
                <Button
                  color="inherit"
                  disabled={busy || !recoveryCode.trim()}
                  onClick={() =>
                    void run(async () => {
                      const recovery =
                        await signInFactorApi.recover(recoveryCode);
                      setSetup(recovery.setup);
                      setTicket(recovery.ticket);
                      setRecoveryCode("");
                    })
                  }
                >
                  {t("firstRun.continueButton")}
                </Button>
              </>
            ) : (
              <>
                {data.hasTotp && (
                  <>
                    <TwoFactorFields
                      value={code}
                      onChange={setCode}
                      disabled={busy}
                      caption={t("twoFactor.caption")}
                      digitAriaLabel={t("twoFactor.digit")}
                    />
                    <Button
                      variant="contained"
                      disabled={busy || code.length !== 6}
                      onClick={() => void run(verify)}
                    >
                      {t("loginButton")}
                    </Button>
                  </>
                )}
                {enroll && (
                  <Button
                    variant="contained"
                    disabled={busy}
                    onClick={() =>
                      void run(async () =>
                        setSetup(await signInFactorApi.setup()),
                      )
                    }
                  >
                    {t("profile:totp.sectionTitle")}
                  </Button>
                )}
                {(data.hasPasskey || enroll) && isPasskeySupported() && (
                  <Button
                    color="inherit"
                    disabled={busy}
                    onClick={() =>
                      void run(
                        async () =>
                          accept(await signInFactorApi.usePasskey(enroll)),
                        t("passkey.errors.failed"),
                      )
                    }
                  >
                    {enroll
                      ? t("profile:passkeys.add")
                      : t("passkey.loginButton")}
                  </Button>
                )}
                {!enroll && (
                  <Button
                    color="inherit"
                    disabled={busy}
                    onClick={() => setRecovering(true)}
                  >
                    {t("profile:recovery.use")}
                  </Button>
                )}
              </>
            )}
          </>
        )}
        <Button
          color="inherit"
          disabled={busy}
          onClick={() =>
            void run(async () => {
              await signInFactorApi.cancel();
              returnToLogin();
            })
          }
        >
          {t("common:actions.cancel")}
        </Button>
        <RecoveryCodesDialog codes={codes} onClose={proceed} />
      </Stack>
    </AuthActionShell>
  );
}
