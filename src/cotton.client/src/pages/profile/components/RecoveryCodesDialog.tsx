import {
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  TextField,
} from "@mui/material";
import { useTranslation } from "react-i18next";

type Props = { codes: string[]; onClose: () => void };

export function RecoveryCodesDialog({ codes, onClose }: Props) {
  const { t } = useTranslation(["profile", "common"]);
  return (
    <Dialog
      open={codes.length > 0}
      fullWidth
      maxWidth="xs"
      slotProps={{
        paper: {
          sx: {
            mx: { xs: 1.5, sm: 4 },
            width: { xs: "calc(100% - 24px)", sm: undefined },
          },
        },
      }}
    >
      <DialogTitle>{t("recovery.title")}</DialogTitle>
      <DialogContent>
        <TextField
          fullWidth
          multiline
          value={codes.join("\n")}
          helperText={t("recovery.save")}
          slotProps={{
            input: { readOnly: true },
            htmlInput: {
              "aria-label": t("recovery.title"),
              spellCheck: false,
              wrap: "off",
              sx: { typography: "body2" },
            },
          }}
        />
      </DialogContent>
      <DialogActions>
        <Button
          component="a"
          href={`data:text/plain;charset=utf-8,${encodeURIComponent(codes.join("\n"))}`}
          download="cotton-recovery-codes.txt"
        >
          {t("common:actions.download")}
        </Button>
        <Button onClick={onClose}>{t("common:actions.close")}</Button>
      </DialogActions>
    </Dialog>
  );
}
