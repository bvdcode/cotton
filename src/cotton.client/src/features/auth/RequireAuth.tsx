import { useAuthStore } from "@shared/store/authStore";
import { useAuth } from "./useAuth";
import type { ReactNode } from "react";
import { Navigate, useLocation } from "react-router-dom";
import { getSafeAuthReturnPath } from "../../shared/utils/authReturnPath";
import { readStringProperty } from "../../shared/utils/typeGuards";
import { Button, Stack, Typography } from "@mui/material";
import { useTranslation } from "react-i18next";
import { AuthActionShell } from "../../shared/ui/AuthActionShell";

const FACTOR_SETUP_PATH = "/settings/factors";

type Props = {
  children: ReactNode;
};

export function RequireAuth({ children }: Props) {
  const { phase, restoreSession } = useAuth();
  const location = useLocation();
  const needsSetup = useAuthStore((state) => state.needsFactorSetup);
  const { t } = useTranslation("common");

  if (phase === "booting") {
    return null;
  }

  if (phase === "anonymous") {
    const from =
      location.pathname === FACTOR_SETUP_PATH
        ? (readStringProperty(location.state, "from") ?? "/")
        : location.pathname + location.search;
    return (
      <Navigate
        to="/login"
        state={{ from: getSafeAuthReturnPath(from) }}
        replace
      />
    );
  }

  if (phase === "unavailable") {
    return (
      <AuthActionShell
        logoAlt="Cotton"
        maxWidth="xs"
        title={t("errors.serverUnavailableTitle")}
      >
        <Stack spacing={3} sx={{ mt: 2.5 }}>
          <Typography
            sx={{
              color: "text.secondary",
            }}
          >
            {t("errors.serverUnavailableDescription")}
          </Typography>
          <Button variant="contained" onClick={() => void restoreSession()}>
            {t("actions.retry")}
          </Button>
        </Stack>
      </AuthActionShell>
    );
  }

  if (needsSetup && location.pathname !== FACTOR_SETUP_PATH) {
    return (
      <Navigate
        to={FACTOR_SETUP_PATH}
        state={{ from: location.pathname + location.search }}
        replace
      />
    );
  }
  return <>{children}</>;
}
