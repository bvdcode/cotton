import {
  FormControlLabel,
  InputAdornment,
  MenuItem,
  Stack,
  Switch,
  TextField,
  Typography,
} from "@mui/material";
import { useTranslation } from "react-i18next";
import type { useShareLinkForm } from "@shared/hooks/useShareLinkForm";
import type { ShareLinkTarget } from "@shared/types/share";
import { shareLinkDurationUnits } from "@shared/utils/shareLinkOptions";

interface ShareLinkSettingsFieldsProps {
  kind: ShareLinkTarget["kind"];
  form: ReturnType<typeof useShareLinkForm>;
}

export const ShareLinkSettingsFields = ({
  kind,
  form,
}: ShareLinkSettingsFieldsProps) => {
  const { t } = useTranslation("files");
  return (
    <>
      <Typography variant="subtitle1">{t("share.options.title")}</Typography>
      {kind === "folder" && (
        <Stack>
          <FormControlLabel
            label={t("share.options.allowUpload")}
            control={
              <Switch
                checked={form.allowUpload}
                onChange={(_, checked) => {
                  form.setAllowUpload(checked);
                  if (!checked) {
                    form.setHideFolderContent(false);
                  }
                }}
              />
            }
          />
          <FormControlLabel
            label={t("share.options.hideFolderContent")}
            control={
              <Switch
                checked={form.hideFolderContent}
                disabled={!form.allowUpload}
                onChange={(_, checked) => form.setHideFolderContent(checked)}
              />
            }
          />
        </Stack>
      )}
      <TextField
        label={t("share.options.name")}
        value={form.name}
        onChange={(event) => form.setName(event.target.value)}
        helperText={
          form.validName
            ? t("share.options.nameHint")
            : t("share.options.invalidName")
        }
        error={!form.validName}
        autoComplete="off"
        fullWidth
        slotProps={{
          input: {
            startAdornment: (
              <InputAdornment position="start">/s/</InputAdornment>
            ),
          },
        }}
      />
      <Stack direction="row" spacing={1}>
        {form.unit !== "never" && (
          <TextField
            label={t("share.options.duration")}
            type="number"
            value={form.duration}
            onChange={(event) => form.setDuration(event.target.value)}
            error={form.minutes === undefined}
            fullWidth
            slotProps={{ htmlInput: { step: "any" } }}
          />
        )}
        <TextField
          select
          label={t("share.options.unit")}
          value={form.unit}
          fullWidth
          onChange={(event) => {
            const selected = shareLinkDurationUnits.find(
              (entry) => entry.key === event.target.value,
            );
            if (selected) {
              form.setUnit(selected.key);
              if (form.duration.length === 0) {
                form.setDuration("1");
              }
            }
          }}
        >
          {shareLinkDurationUnits.map((entry) => (
            <MenuItem key={entry.key} value={entry.key}>
              {t(`share.options.units.${entry.key}`)}
            </MenuItem>
          ))}
        </TextField>
      </Stack>
      {form.minutes === undefined && (
        <Typography variant="caption" color="error">
          {t("share.options.invalidDuration")}
        </Typography>
      )}
    </>
  );
};
