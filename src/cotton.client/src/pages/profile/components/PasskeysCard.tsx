import { getApiErrorCode } from "@shared/api/httpClient";
import { needsRecentFactor } from "@shared/api/recoveryCodesApi";
import {
  Alert,
  Box,
  Button,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  IconButton,
  Stack,
  TextField,
  Tooltip,
  Typography,
  useMediaQuery,
  useTheme,
} from "@mui/material";
import AddIcon from "@mui/icons-material/Add";
import DeleteOutlineIcon from "@mui/icons-material/DeleteOutlined";
import EditOutlinedIcon from "@mui/icons-material/EditOutlined";
import KeyOutlinedIcon from "@mui/icons-material/KeyOutlined";
import PhonelinkLockOutlinedIcon from "@mui/icons-material/PhonelinkLockOutlined";
import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import {
  passkeysApi,
  type PasskeyAuthenticatorKind,
  type PasskeyCredential,
} from "../../../shared/api/passkeysApi";
import {
  createPasskey,
  isPasskeySupported,
} from "../../../shared/passkeys/webauthn";
import {
  formatPasskeyDateTime,
  isPasskeyCreationCancelled,
  resolvePasskeyDisplayName,
} from "../../../shared/passkeys/passkeyDisplay";
import { RecoveryCodeSettings } from "./RecoveryCodeSettings";
import { RecoveryCodesDialog } from "./RecoveryCodesDialog";
import { ProfileAccordionCard } from "./ProfileAccordionCard";

const defaultNameKeys: Record<
  PasskeyAuthenticatorKind,
  | "passkeys.defaultNames.passkey"
  | "passkeys.defaultNames.securityKey"
  | "passkeys.defaultNames.device"
> = {
  Unknown: "passkeys.defaultNames.passkey",
  SecurityKey: "passkeys.defaultNames.securityKey",
  Device: "passkeys.defaultNames.device",
};

export const PasskeysCard = ({
  showRecovery = true,
}: {
  showRecovery?: boolean;
}) => {
  const { t } = useTranslation("profile");
  const [revision, setRevision] = useState(0);
  const [codes, setCodes] = useState<string[]>([]);
  const theme = useTheme();
  const fullScreenRenameDialog = useMediaQuery(theme.breakpoints.down("sm"));
  const [credentials, setCredentials] = useState<PasskeyCredential[]>([]);
  const [loading, setLoading] = useState(true);
  const [adding, setAdding] = useState(false);
  const [deletingId, setDeletingId] = useState<string | null>(null);
  const [renameCredential, setRenameCredential] =
    useState<PasskeyCredential | null>(null);
  const [renameName, setRenameName] = useState("");
  const [renaming, setRenaming] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const localizedDefaultNames: Record<PasskeyAuthenticatorKind, string> = {
    Unknown: t(defaultNameKeys.Unknown),
    SecurityKey: t(defaultNameKeys.SecurityKey),
    Device: t(defaultNameKeys.Device),
  };

  useEffect(() => {
    let mounted = true;

    const load = async () => {
      setLoading(true);
      try {
        const response = await passkeysApi.list();
        if (mounted) {
          setCredentials(response);
        }
      } catch {
        if (mounted) {
          setError(t("passkeys.errors.loadFailed"));
        }
      } finally {
        if (mounted) {
          setLoading(false);
        }
      }
    };

    void load();

    return () => {
      mounted = false;
    };
  }, [revision, t]);

  const openRenameDialog = (credential: PasskeyCredential) => {
    setRenameCredential(credential);
    setRenameName(credential.label ?? "");
  };

  const closeRenameDialog = () => {
    if (renaming) return;
    setRenameCredential(null);
    setRenameName("");
  };

  const handleAdd = async () => {
    if (!isPasskeySupported()) {
      setError(t("passkeys.errors.notSupported"));
      return;
    }

    setAdding(true);
    setError(null);
    try {
      const optionsResponse = await passkeysApi.beginRegistration(null);
      const credential = await createPasskey(optionsResponse.options);
      if (!credential) {
        setError(t("passkeys.errors.cancelled"));
        return;
      }

      const saved = await passkeysApi.finishRegistration(
        optionsResponse.requestId,
        null,
        credential,
      );
      const { recoveryCodes, ...credentialInfo } = saved;
      setCodes(recoveryCodes ?? []);
      setCredentials((current) => [credentialInfo, ...current]);
    } catch (caught) {
      if (getApiErrorCode(caught) === "sign_in_factors_changed") {
        setRevision((current) => current + 1);
        setError(t("passkeys.errors.factorsChanged"));
        return;
      }
      if (isPasskeyCreationCancelled(caught)) {
        setError(t("passkeys.errors.cancelled"));
      } else if (needsRecentFactor(caught)) {
        setError(t("recovery.signIn"));
      } else {
        setError(t("passkeys.errors.addFailed"));
      }
    } finally {
      setAdding(false);
    }
  };

  const handleRename = async () => {
    if (!renameCredential || renaming) return;

    const trimmedName = renameName.trim();
    setRenaming(true);
    setError(null);
    try {
      const updated = await passkeysApi.setLabel(
        renameCredential.id,
        trimmedName || null,
      );
      setCredentials((current) =>
        current.map((credential) =>
          credential.id === updated.id ? updated : credential,
        ),
      );
      closeRenameDialog();
    } catch {
      setError(t("passkeys.errors.renameFailed"));
    } finally {
      setRenaming(false);
    }
  };

  const handleDelete = async (credentialId: string) => {
    setDeletingId(credentialId);
    setError(null);
    try {
      await passkeysApi.delete(credentialId);
      setCredentials((current) =>
        current.filter((credential) => credential.id !== credentialId),
      );
    } catch (caught) {
      setError(
        t(
          needsRecentFactor(caught)
            ? "recovery.signIn"
            : "passkeys.errors.deleteFailed",
        ),
      );
    } finally {
      setDeletingId(null);
    }
  };

  return (
    <>
      <RecoveryCodesDialog codes={codes} onClose={() => setCodes([])} />
      <ProfileAccordionCard
        id="passkeys-header"
        ariaControls="passkeys-content"
        icon={<KeyOutlinedIcon color="primary" />}
        title={t("passkeys.title")}
        description={t("passkeys.description")}
        count={credentials.length}
      >
        <Stack
          spacing={2}
          sx={{
            paddingY: 2,
          }}
        >
          <Box>
            <Button
              variant="contained"
              startIcon={
                adding ? (
                  <CircularProgress color="inherit" size={16} />
                ) : (
                  <AddIcon />
                )
              }
              onClick={handleAdd}
              disabled={adding || loading}
            >
              {adding ? t("passkeys.adding") : t("passkeys.add")}
            </Button>
          </Box>

          {error && <Alert severity="error">{error}</Alert>}

          {loading ? (
            <Box
              sx={{
                display: "flex",
                alignItems: "center",
                gap: 1.5,
              }}
            >
              <CircularProgress size={18} />
              <Typography
                variant="body2"
                sx={{
                  color: "text.secondary",
                }}
              >
                {t("passkeys.loading")}
              </Typography>
            </Box>
          ) : credentials.length === 0 ? (
            <Alert severity="info">{t("passkeys.empty")}</Alert>
          ) : (
            <Stack spacing={1}>
              {credentials.map((credential) => {
                const title = resolvePasskeyDisplayName(
                  credential,
                  localizedDefaultNames,
                );

                return (
                  <Box
                    key={credential.id}
                    sx={{
                      display: "flex",
                      alignItems: "center",
                      gap: 1.5,
                      py: 1,
                      borderBottom: "1px solid",
                      borderColor: "divider",
                      "&:last-of-type": {
                        borderBottom: 0,
                      },
                    }}
                  >
                    <PhonelinkLockOutlinedIcon color="action" />
                    <Box sx={{ flex: 1, minWidth: 0 }}>
                      <Typography
                        noWrap
                        title={title}
                        sx={{
                          fontWeight: 600,
                        }}
                      >
                        {title}
                      </Typography>
                      <Typography
                        variant="body2"
                        noWrap
                        sx={{
                          color: "text.secondary",
                        }}
                      >
                        {credential.lastUsedAt
                          ? t("passkeys.lastUsed", {
                              date: formatPasskeyDateTime(
                                credential.lastUsedAt,
                              ),
                            })
                          : t("passkeys.created", {
                              date: formatPasskeyDateTime(credential.createdAt),
                            })}
                      </Typography>
                    </Box>
                    <Tooltip title={t("passkeys.rename.button")}>
                      <span>
                        <IconButton
                          aria-label={t("passkeys.rename.button")}
                          onClick={() => openRenameDialog(credential)}
                          disabled={Boolean(deletingId)}
                        >
                          <EditOutlinedIcon />
                        </IconButton>
                      </span>
                    </Tooltip>
                    <Tooltip title={t("passkeys.delete")}>
                      <span>
                        <IconButton
                          aria-label={t("passkeys.delete")}
                          color="error"
                          onClick={() => void handleDelete(credential.id)}
                          disabled={deletingId === credential.id}
                        >
                          {deletingId === credential.id ? (
                            <CircularProgress color="inherit" size={18} />
                          ) : (
                            <DeleteOutlineIcon />
                          )}
                        </IconButton>
                      </span>
                    </Tooltip>
                  </Box>
                );
              })}
            </Stack>
          )}
        </Stack>
        {showRecovery && credentials.length > 0 && <RecoveryCodeSettings />}
      </ProfileAccordionCard>

      <Dialog
        open={Boolean(renameCredential)}
        onClose={closeRenameDialog}
        maxWidth="xs"
        fullWidth
        fullScreen={fullScreenRenameDialog}
        aria-labelledby="passkey-rename-dialog-title"
        aria-describedby="passkey-rename-dialog-description"
      >
        <DialogTitle id="passkey-rename-dialog-title">
          {t("passkeys.rename.title")}
        </DialogTitle>
        <Box
          component="form"
          onSubmit={(event) => {
            event.preventDefault();
            void handleRename();
          }}
        >
          <DialogContent>
            <Stack
              spacing={2}
              sx={{
                pt: 1,
              }}
            >
              <Typography
                id="passkey-rename-dialog-description"
                variant="body2"
                sx={{
                  color: "text.secondary",
                }}
              >
                {t("passkeys.rename.description")}
              </Typography>
              <TextField
                autoFocus
                label={t("passkeys.rename.nameLabel")}
                value={renameName}
                onChange={(event) => setRenameName(event.target.value)}
                fullWidth
              />
            </Stack>
          </DialogContent>
          <DialogActions sx={{ flexWrap: "wrap" }}>
            <Button
              type="button"
              onClick={closeRenameDialog}
              disabled={renaming}
            >
              {t("passkeys.rename.cancel")}
            </Button>
            <Button type="submit" variant="contained" disabled={renaming}>
              {renaming ? (
                <>
                  <CircularProgress color="inherit" size={16} sx={{ mr: 1 }} />
                  {t("passkeys.rename.saving")}
                </>
              ) : (
                t("passkeys.rename.save")
              )}
            </Button>
          </DialogActions>
        </Box>
      </Dialog>
    </>
  );
};
