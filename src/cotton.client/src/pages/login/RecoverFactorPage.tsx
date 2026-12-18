import { useState } from "react";
import { Alert, Button, Stack, TextField } from "@mui/material";
import { Link, useLocation, useNavigate } from "react-router-dom";
import { useTranslation } from "react-i18next";
import { getApiErrorCode } from "@shared/api/httpClient";
import {
  recoveryCodesApi,
  type RecoverySetup,
} from "@shared/api/recoveryCodesApi";
import { AuthActionShell } from "@shared/ui/AuthActionShell";
import { readStringProperty } from "@shared/utils/typeGuards";
import { OidcProviderButtons } from "./components/OidcProviderButtons";
import { TotpSetupForm } from "../profile/components/TotpSetupForm";

export function RecoverFactorPage() {
  const { t } = useTranslation(["profile", "login", "common"]);
  const navigate = useNavigate();
  const { state } = useLocation();
  const from = readStringProperty(state, "from");
  const recoveryUrl = from
    ? `/login/recover?from=${encodeURIComponent(from)}`
    : "/login/recover";
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [code, setCode] = useState("");
  const [otp, setOtp] = useState("");
  const [setup, setSetup] = useState<RecoverySetup | null>(null);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const submit = async () => {
    if (busy) {
      return;
    }
    setBusy(true);
    setError("");
    try {
      if (setup) {
        await recoveryCodesApi.confirm(setup.ticket, otp);
        navigate("/login", { replace: true, state });
      } else {
        setSetup(await recoveryCodesApi.begin(username, password, code));
        setPassword("");
        setCode("");
      }
    } catch (failure) {
      if (getApiErrorCode(failure) === "factor_recovery_expired") {
        setSetup(null);
        setOtp("");
        setError(t("recovery.expired"));
      } else {
        setError(t(setup ? "recovery.confirmFailed" : "recovery.invalid"));
      }
    } finally {
      setBusy(false);
    }
  };
  return (
    <AuthActionShell title={t("recovery.use")} logoAlt="Cotton">
      <Stack spacing={2} sx={{ mt: 2 }}>
        {setup ? (
          <TotpSetupForm
            totpSetup={setup.setup}
            totpCode={otp}
            totpConfirmLoading={busy}
            onTotpCodeChange={setOtp}
            onConfirm={() => void submit()}
            onCopySecret={() =>
              void navigator.clipboard
                .writeText(setup.setup.secretBase32)
                .catch(() => setError(t("recovery.failed")))
            }
          />
        ) : (
          <Stack
            component="form"
            spacing={2}
            onSubmit={(e) => {
              e.preventDefault();
              void submit();
            }}
          >
            <TextField
              required
              label={t("login:usernameLabel")}
              autoComplete="username"
              value={username}
              onChange={(e) => setUsername(e.target.value)}
            />
            <TextField
              required
              label={t("login:passwordLabel")}
              autoComplete="current-password"
              type="password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
            />
            <TextField
              required
              label={t("recovery.code")}
              autoComplete="off"
              value={code}
              onChange={(e) => setCode(e.target.value)}
            />
            <Button type="submit" variant="contained" disabled={busy}>
              {t("login:firstRun.continueButton")}
            </Button>
          </Stack>
        )}
        <OidcProviderButtons
          disabled={busy}
          visible={!setup}
          trustDevice={false}
          returnUrl={recoveryUrl}
        />
        {error && <Alert severity="error">{error}</Alert>}
        <Button component={Link} to="/login" state={state} color="inherit">
          {t("common:actions.cancel")}
        </Button>
      </Stack>
    </AuthActionShell>
  );
}
