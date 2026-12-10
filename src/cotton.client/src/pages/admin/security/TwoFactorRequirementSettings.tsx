import { Alert, FormControlLabel, Switch } from "@mui/material";
import { useMutation } from "@tanstack/react-query";
import { useConfirm } from "material-ui-confirm";
import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { isAxiosError } from "../../../shared/api/httpClient";
import { settingsApi } from "../../../shared/api/settingsApi";
import { useServerInfoStore } from "../../../shared/store/serverInfoStore";
import { SettingsSection } from "../settings/SettingsSection";

export const TwoFactorRequirementSettings = () => {
  const { t } = useTranslation("admin");
  const confirm = useConfirm();
  const enabled = useServerInfoStore((state) => state.data?.requireTwoFactor);
  const loading = useServerInfoStore((state) => state.loading);
  const error = useServerInfoStore((state) => state.error);
  const fetchServerInfo = useServerInfoStore((state) => state.fetchServerInfo);
  const [confirming, setConfirming] = useState(false);

  useEffect(() => {
    void fetchServerInfo({ force: true });
  }, [fetchServerInfo]);

  const save = useMutation({
    mutationFn: (value: boolean) => settingsApi.setTwoFactorRequirement(value),
    onSuccess: () => fetchServerInfo({ force: true }),
  });
  const sessionRequired =
    isAxiosError<{ code?: string }>(save.error) &&
    save.error.response?.data?.code === "two_factor_session_required";
  const change = async (next: boolean) => {
    setConfirming(true);
    save.reset();
    try {
      const { confirmed } = await confirm({
        title: t("authenticationPolicy.changeTitle"),
        confirmationText: t("settings.actions.save"),
      });
      if (confirmed) {
        save.mutate(next);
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
      <FormControlLabel
        label={t("authenticationPolicy.requireTwoFactor")}
        control={
          <Switch
            checked={enabled === true}
            disabled={
              enabled === undefined || loading || confirming || save.isPending
            }
            onChange={(_, checked) => void change(checked)}
          />
        }
      />
      {enabled === true && (
        <Alert severity="info">
          {t("authenticationPolicy.enforcementPending")}
        </Alert>
      )}
      {error && (
        <Alert severity="error">{t("settings.errors.loadFailed")}</Alert>
      )}
      {save.isError && (
        <Alert severity="error">
          {sessionRequired
            ? t("authenticationPolicy.sessionRequired")
            : t("settings.errors.saveFailed")}
        </Alert>
      )}
    </SettingsSection>
  );
};
