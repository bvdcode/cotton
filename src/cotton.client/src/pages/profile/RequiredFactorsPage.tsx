import { Alert, Button, Stack } from "@mui/material";
import { useAuth } from "@features/auth";
import { authApi } from "@shared/api/authApi";
import { httpClient, isAxiosError } from "@shared/api/httpClient";
import { useAuthStore } from "@shared/store/authStore";
import { AuthActionShell } from "@shared/ui/AuthActionShell";
import { readStringProperty } from "@shared/utils/typeGuards";
import { useTranslation } from "react-i18next";
import { useLocation, useNavigate } from "react-router-dom";
import { useEffect, useState } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { TotpSettingsCard, PasskeysCard } from "./components";

export function RequiredFactorsPage() {
  const { user, setAuthenticated, logout } = useAuth();
  const { t } = useTranslation(["admin", "login", "common"]);
  const navigate = useNavigate();
  const location = useLocation();
  const [error, setError] = useState("");
  const queryClient = useQueryClient();
  const userId = user?.id;
  const queryKey = ["required-factors", userId];
  const profile = useQuery({
    queryKey,
    queryFn: authApi.me,
    enabled: Boolean(userId),
    gcTime: 0,
    refetchOnMount: "always",
  });
  useEffect(() => {
    if (profile.data && profile.data.id === userId) {
      setAuthenticated(true, profile.data);
    }
  }, [profile.data, setAuthenticated, userId]);

  const resume = async () => {
    try {
      await httpClient.get("auth/factor-status");
      useAuthStore.getState().setNeedsFactorSetup(false);
      navigate(readStringProperty(location.state, "from") ?? "/", {
        replace: true,
      });
    } catch (failure) {
      if (
        isAxiosError<{ code?: string }>(failure) &&
        failure.response?.data?.code === "mfa_setup_required"
      ) {
        void profile.refetch();
        setError(t("login:twoFactor.setupRequired"));
        return;
      }
      setError(t("common:errors.serverUnavailableDescription"));
    }
  };
  if (!user) {
    return null;
  }
  return (
    <AuthActionShell
      title={t("login:twoFactor.setupTitle")}
      logoAlt="Cotton"
      fullScreenOnMobile
    >
      <Stack spacing={2} sx={{ mt: 2 }}>
        {profile.data && profile.data.id === userId && (
          <TotpSettingsCard
            user={profile.data}
            onUserUpdate={(updated) =>
              queryClient.setQueryData(queryKey, updated)
            }
          />
        )}
        {profile.isError && (
          <Alert severity="warning">
            <Stack spacing={1}>
              {t("common:errors.serverUnavailableDescription")}
              <Button color="inherit" onClick={() => void profile.refetch()}>
                {t("common:actions.retry")}
              </Button>
            </Stack>
          </Alert>
        )}
        <PasskeysCard
          showRecovery={false}
          username={profile.data?.username ?? user.username}
          totpEnabled={Boolean(profile.data?.isTotpEnabled ?? user.isTotpEnabled)}
        />
        {error && !profile.isError && <Alert severity="warning">{error}</Alert>}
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
