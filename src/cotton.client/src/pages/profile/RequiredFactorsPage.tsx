import { Alert, Button, Stack } from "@mui/material";
import { useAuth } from "@features/auth";
import { httpClient, isAxiosError } from "@shared/api/httpClient";
import { useAuthStore } from "@shared/store/authStore";
import { AuthActionShell } from "@shared/ui/AuthActionShell";
import { readStringProperty } from "@shared/utils/typeGuards";
import { useTranslation } from "react-i18next";
import { useLocation, useNavigate } from "react-router-dom";
import { useState } from "react";
import { TotpSettingsCard, PasskeysCard } from "./components";

export function RequiredFactorsPage() {
  const { user, setAuthenticated, logout } = useAuth();
  const { t } = useTranslation(["admin", "login", "common"]);
  const navigate = useNavigate();
  const location = useLocation();
  const [error, setError] = useState("");
  const resume = async () => {
    try {
      await httpClient.get("auth/factor-status");
      useAuthStore.getState().setNeedsFactorSetup(false);
      navigate(readStringProperty(location.state, "from") ?? "/", {
        replace: true,
      });
    } catch (failure) {
      setError(
        isAxiosError<{ code?: string }>(failure) &&
          failure.response?.data?.code === "mfa_setup_required"
          ? t("login:twoFactor.setupRequired")
          : t("common:errors.serverUnavailableDescription"),
      );
    }
  };
  if (!user) {
    return null;
  }
  return (
    <AuthActionShell title={t("login:twoFactor.setupTitle")} logoAlt="Cotton">
      <Stack spacing={2} sx={{ mt: 2 }}>
        <TotpSettingsCard
          user={user}
          onUserUpdate={(updated) => setAuthenticated(true, updated)}
        />
        <PasskeysCard showRecovery={false} />
        {error && <Alert severity="warning">{error}</Alert>}
        <Button variant="contained" onClick={() => void resume()}>
          {t("login:firstRun.continueButton")}
        </Button>
        <Button onClick={() => void logout()}>
          {t("common:userMenu.logout")}
        </Button>
      </Stack>
    </AuthActionShell>
  );
}
