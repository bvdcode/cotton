import { Check, ContentCopy, Share } from "@mui/icons-material";
import {
  Alert,
  Button,
  CircularProgress,
  Collapse,
  Dialog,
  DialogActions,
  DialogContent,
  Divider,
  Fade,
  IconButton,
  InputAdornment,
  Stack,
  TextField,
  Tooltip,
  Zoom,
  useMediaQuery,
  useTheme,
} from "@mui/material";
import { useId, useState, type FormEvent } from "react";
import { useTranslation } from "react-i18next";
import { useShareLinkForm } from "@shared/hooks/useShareLinkForm";
import type { PressOrigin, ShareLinkTarget } from "@shared/types/share";
import { NodePeopleSection } from "./NodePeopleSection";
import { ShareLinkDialogTitle } from "./ShareLinkDialogTitle";
import { ShareLinkSettingsFields } from "./ShareLinkSettingsFields";

interface ShareLinkDialogProps {
  target: ShareLinkTarget;
  origin?: PressOrigin;
  onClose: () => void;
}

export const ShareLinkDialog = ({
  target,
  origin,
  onClose,
}: ShareLinkDialogProps) => {
  const { t } = useTranslation(["files", "common"]);
  const titleId = useId();
  const { duration } = useTheme().transitions;
  const reducedMotion = useMediaQuery("(prefers-reduced-motion: reduce)");
  const [open, setOpen] = useState(true);
  const form = useShareLinkForm(target);
  const peopleEnabled = target.kind === "folder" && !target.encrypted;
  const closeDialog = () => setOpen(false);

  return (
    <Dialog
      open={open}
      onClose={closeDialog}
      transitionDuration={
        reducedMotion
          ? 0
          : { enter: duration.complex, exit: duration.leavingScreen }
      }
      onClick={(event) => event.stopPropagation()}
      onKeyDown={(event) => {
        if (event.key !== "Escape") {
          event.stopPropagation();
        }
      }}
      fullWidth
      maxWidth="xs"
      aria-labelledby={titleId}
      slots={{ transition: origin ? Zoom : Fade }}
      slotProps={{
        transition: {
          onExited: onClose,
          style: origin && { transformOrigin: `${origin.x}px ${origin.y}px` },
        },
        paper: {
          component: "form",
          sx: {
            "& .MuiInputLabel-root.Mui-focused:not(.Mui-error)": {
              color: "text.primary",
            },
            "& .MuiOutlinedInput-root.Mui-focused:not(.Mui-error) .MuiOutlinedInput-notchedOutline":
              {
                borderColor: "text.primary",
              },
          },
          onSubmit: (event: FormEvent<HTMLDivElement>) => {
            event.preventDefault();
            form.createLink();
          },
        },
      }}
    >
      <ShareLinkDialogTitle
        id={titleId}
        title={t("common:actions.share")}
        name={target.name}
      />
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
            <TextField
              label={t("share.options.link")}
              value={form.link}
              disabled={!form.link}
              fullWidth
              slotProps={{
                input: {
                  readOnly: true,
                  endAdornment: (
                    <InputAdornment position="end">
                      {form.pending ? (
                        <CircularProgress
                          size={20}
                          aria-label={t("share.options.create")}
                        />
                      ) : (
                        <Tooltip title={form.copyLabel}>
                          <span>
                            <IconButton
                              aria-label={form.copyLabel}
                              disabled={!form.link}
                              onClick={() => void form.copyLink()}
                              edge="end"
                            >
                              {form.copied ? <Check /> : <ContentCopy />}
                            </IconButton>
                          </span>
                        </Tooltip>
                      )}
                    </InputAdornment>
                  ),
                },
              }}
            />
            {form.canSend && (
              <Tooltip title={t("common:actions.share")}>
                <span>
                  <IconButton
                    aria-label={t("common:actions.share")}
                    disabled={!form.link}
                    onClick={() => void form.sendLink()}
                  >
                    <Share />
                  </IconButton>
                </span>
              </Tooltip>
            )}
          </Stack>
          {form.error && (
            <Collapse in appear timeout={reducedMotion ? 0 : "auto"}>
              <Alert severity="error">{form.error}</Alert>
            </Collapse>
          )}
          {peopleEnabled && (
            <>
              <NodePeopleSection nodeId={target.id} />
              <Divider />
            </>
          )}
          <ShareLinkSettingsFields kind={target.kind} form={form} />
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button color="inherit" onClick={closeDialog}>
          {t("common:actions.close")}
        </Button>
        {form.needsCreation && (
          <Button
            type="submit"
            variant="contained"
            disabled={
              form.pending || !form.validName || form.minutes === undefined
            }
          >
            {t("share.options.create")}
          </Button>
        )}
      </DialogActions>
    </Dialog>
  );
};
