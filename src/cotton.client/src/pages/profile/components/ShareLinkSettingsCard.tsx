import { Link as LinkIcon } from "@mui/icons-material";
import { Alert, Button, MenuItem, Stack, TextField } from "@mui/material";
import { useCallback, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import { useConfirm } from "material-ui-confirm";
import {
  selectShareLinkExpireAfterMinutes,
  selectShareLinkNeverExpiresWarningDismissed,
  selectShareClickMode,
  useUserPreferencesStore,
  USER_PREFERENCE_KEYS,
} from "../../../shared/store/userPreferencesStore";
import { ProfileAccordionCard } from "./ProfileAccordionCard";
import { authApi } from "../../../shared/api/authApi";
import { queryClient } from "../../../shared/api/queries/queryClient";
import { invalidateSharedLinksQueries } from "../../../shared/api/queries/sharedLinks";
import { shareLinkExpirationPresets } from "../../../shared/utils/shareLinkExpiration";

export const ShareLinkSettingsCard = () => {
  const { t } = useTranslation(["profile", "files"]);
  const confirm = useConfirm();

  const expireAfterMinutes = useUserPreferencesStore(
    selectShareLinkExpireAfterMinutes,
  );
  const updatePreferences = useUserPreferencesStore((s) => s.updatePreferences);
  const setExpiration = useUserPreferencesStore(
    (s) => s.setShareLinkExpireAfterMinutes,
  );
  const warningDismissed = useUserPreferencesStore(
    selectShareLinkNeverExpiresWarningDismissed,
  );
  const shareClickMode = useUserPreferencesStore(selectShareClickMode);
  const setShareClickMode = useUserPreferencesStore((s) => s.setShareClickMode);

  const [invalidating, setInvalidating] = useState(false);
  const [invalidated, setInvalidated] = useState(false);
  const [invalidateError, setInvalidateError] = useState("");

  const selectedPreset = useMemo(
    () =>
      shareLinkExpirationPresets.find((p) => p.minutes === expireAfterMinutes)
        ?.key ?? "",
    [expireAfterMinutes],
  );

  const handleExpirationChange = (key: string) => {
    const preset = shareLinkExpirationPresets.find((p) => p.key === key);
    if (preset) {
      setExpiration(preset.minutes);
    }
  };

  const handleClickModeChange = (value: string) => {
    if (value === "quick" || value === "dialog") {
      setShareClickMode(value);
    }
  };

  const handleInvalidateAll = useCallback(async () => {
    await confirm({
      title: t("shareLinks.invalidateConfirmTitle"),
      description: t("shareLinks.invalidateConfirmDescription"),
      confirmationText: t("shareLinks.invalidateAll"),
    }).then(async (result) => {
      if (result.confirmed) {
        setInvalidateError("");
        setInvalidated(false);
        setInvalidating(true);
        try {
          await authApi.invalidateShareLinks();
          void invalidateSharedLinksQueries(queryClient);
          setInvalidated(true);
        } catch {
          setInvalidateError(t("shareLinks.errors.invalidateFailed"));
        } finally {
          setInvalidating(false);
        }
      }
    });
  }, [confirm, t]);

  return (
    <ProfileAccordionCard
      id="share-links-header"
      ariaControls="share-links-content"
      icon={<LinkIcon color="primary" />}
      title={t("shareLinks.title")}
      description={t("shareLinks.description")}
      warning={
        expireAfterMinutes === null
          ? t("shareLinks.neverExpiresWarning")
          : undefined
      }
    >
      <Stack spacing={2} sx={{ paddingY: 2 }}>
        <Stack
          direction={{ xs: "column", sm: "row" }}
          spacing={2}
          useFlexGap
          sx={{ flexWrap: { sm: "wrap" } }}
        >
          <TextField
            select
            fullWidth
            size="small"
            label={t("files:share.options.duration")}
            sx={{ flex: { sm: "1 1 160px" } }}
            value={selectedPreset}
            onChange={(event) => handleExpirationChange(event.target.value)}
          >
            {shareLinkExpirationPresets.map((preset) => (
              <MenuItem key={preset.key} value={preset.key}>
                {t(`shareLinks.presets.${preset.key}`)}
              </MenuItem>
            ))}
          </TextField>

          <TextField
            select
            fullWidth
            size="small"
            label={t("shareLinks.clickMode.label")}
            sx={{ flex: { sm: "2 1 280px" } }}
            value={shareClickMode ?? ""}
            onChange={(event) => handleClickModeChange(event.target.value)}
          >
            <MenuItem value="quick">
              {t("files:share.clickMode.quick")}
            </MenuItem>
            <MenuItem value="dialog">
              {t("files:share.clickMode.dialog")}
            </MenuItem>
          </TextField>

          <Button
            variant="outlined"
            color="error"
            onClick={handleInvalidateAll}
            disabled={invalidating}
          >
            {invalidating
              ? t("shareLinks.invalidating")
              : t("shareLinks.invalidateAll")}
          </Button>
        </Stack>

        {invalidated && (
          <Alert severity="success">{t("shareLinks.invalidated")}</Alert>
        )}
        {invalidateError && <Alert severity="error">{invalidateError}</Alert>}
        {expireAfterMinutes === null && !warningDismissed && (
          <Alert
            severity="warning"
            action={
              <Button
                color="inherit"
                size="small"
                onClick={() =>
                  void updatePreferences({
                    [USER_PREFERENCE_KEYS.shareLinkNeverExpiresWarningDismissed]:
                      "true",
                  })
                }
              >
                {t("shareLinks.dismissWarning")}
              </Button>
            }
          >
            {t("shareLinks.neverExpiresDescription")}
          </Alert>
        )}
      </Stack>
    </ProfileAccordionCard>
  );
};
