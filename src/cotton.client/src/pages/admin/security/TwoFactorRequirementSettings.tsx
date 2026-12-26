import { Alert, MenuItem, TextField } from "@mui/material";
import { useMutation } from "@tanstack/react-query";
import { useConfirm } from "material-ui-confirm";
import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { getApiErrorCode } from "../../../shared/api/httpClient";
import { settingsApi } from "../../../shared/api/settingsApi";
import { useServerInfoStore } from "../../../shared/store/serverInfoStore";
import { SettingsSection } from "../settings/SettingsSection";

const options = ["off", "required", "exceptOpenId"] as const;

function saveErrorKey(code?: string) {
  switch (code) {
    case "two_factor_session_required":
      return "authenticationPolicy.sessionRequired";
    case "two_factor_https_required":
      return "authenticationPolicy.httpsRequired";
    default:
      return "settings.errors.saveFailed";
  }
}

export const TwoFactorRequirementSettings = () => {
  const { t } = useTranslation("admin");
  const confirm = useConfirm();
  const enabled = useServerInfoStore((state) => state.data?.requireTwoFactor);
  const exemptOpenId = useServerInfoStore(
    (state) => state.data?.exemptOpenIdFromTwoFactor,
  );
  const loading = useServerInfoStore((state) => state.loading);
  const error = useServerInfoStore((state) => state.error);
  const fetchServerInfo = useServerInfoStore((state) => state.fetchServerInfo);
  const [confirming, setConfirming] = useState(false);

  useEffect(() => {
    void fetchServerInfo({ force: true });
  }, [fetchServerInfo]);

  const save = useMutation({
    mutationFn: settingsApi.setTwoFactorRequirement,
    onSuccess: () => fetchServerInfo({ force: true }),
  });
  const change = async (next: string) => {
    setConfirming(true);
    save.reset();
    try {
      const { confirmed } = await confirm({
        title: t("authenticationPolicy.changeTitle"),
        confirmationText: t("settings.actions.save"),
      });
      if (confirmed) {
        save.mutate({
          enabled: next !== "off",
          exemptOpenIdFromTwoFactor: next === "exceptOpenId",
        });
      }
    } finally {
      setConfirming(false);
    }
  };

  if (!loading && !error && enabled === undefined) {
    return null;
  }

  return (
    <SettingsSection
      title={t("authenticationPolicy.title")}
      status={save.isPending ? "saving" : loading ? "loading" : "idle"}
    >
      <TextField
        select
        size="small"
        fullWidth
        label={t("authenticationPolicy.requireTwoFactor")}
        value={enabled ? (exemptOpenId ? "exceptOpenId" : "required") : "off"}
        disabled={
          enabled === undefined || loading || confirming || save.isPending
        }
        onChange={(event) => void change(event.target.value)}
      >
        {options.map((option) => (
          <MenuItem value={option} key={option}>
            {t(`authenticationPolicy.${option}`)}
          </MenuItem>
        ))}
      </TextField>
      {error && (
        <Alert severity="error">{t("settings.errors.loadFailed")}</Alert>
      )}
      {save.isError && (
        <Alert severity="error">
          {t(saveErrorKey(getApiErrorCode(save.error)))}
        </Alert>
      )}
    </SettingsSection>
  );
};
