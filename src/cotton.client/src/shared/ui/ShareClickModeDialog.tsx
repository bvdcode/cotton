import { OpenInNew, Send } from "@mui/icons-material";
import {
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  List,
  ListItemButton,
  ListItemIcon,
  ListItemText,
  useMediaQuery,
} from "@mui/material";
import { useState } from "react";
import { useTranslation } from "react-i18next";
import type { ShareClickMode } from "../types/shareClickMode";

interface ShareClickModeDialogProps {
  onSelect: (mode: ShareClickMode) => void;
  onClose: () => void;
}

export const ShareClickModeDialog = ({
  onSelect,
  onClose,
}: ShareClickModeDialogProps) => {
  const { t } = useTranslation(["files", "common"]);
  const reducedMotion = useMediaQuery("(prefers-reduced-motion: reduce)");
  const [open, setOpen] = useState(true);

  const closeDialog = () => {
    setOpen(false);
  };

  const selectMode = (mode: ShareClickMode) => {
    onSelect(mode);
    closeDialog();
  };

  return (
    <Dialog
      open={open}
      onClose={closeDialog}
      transitionDuration={reducedMotion ? 0 : undefined}
      onClick={(event) => event.stopPropagation()}
      onKeyDown={(event) => {
        if (event.key !== "Escape") {
          event.stopPropagation();
        }
      }}
      fullWidth
      maxWidth="xs"
      slotProps={{ transition: { onExited: () => onClose() } }}
    >
      <DialogTitle>{t("share.clickMode.title")}</DialogTitle>
      <DialogContent>
        <List disablePadding>
          <ListItemButton onClick={() => selectMode("quick")}>
            <ListItemIcon>
              <Send />
            </ListItemIcon>
            <ListItemText
              primary={t("share.clickMode.quick")}
              secondary={t("share.clickMode.quickDetails")}
            />
          </ListItemButton>
          <ListItemButton onClick={() => selectMode("dialog")}>
            <ListItemIcon>
              <OpenInNew />
            </ListItemIcon>
            <ListItemText
              primary={t("share.clickMode.dialog")}
              secondary={t("share.clickMode.dialogDetails")}
            />
          </ListItemButton>
        </List>
      </DialogContent>
      <DialogActions>
        <Button color="inherit" onClick={closeDialog}>
          {t("common:actions.cancel")}
        </Button>
      </DialogActions>
    </Dialog>
  );
};
