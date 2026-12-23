import { useState } from "react";
import { Alert, Button, Stack } from "@mui/material";
import { useConfirm } from "material-ui-confirm";
import { useTranslation } from "react-i18next";
import {
  recoveryCodesApi,
  needsRecentFactor,
} from "@shared/api/recoveryCodesApi";
import { RecoveryCodesDialog } from "./RecoveryCodesDialog";
import { useRecentFactor } from "./useRecentFactor";

export function RecoveryCodeSettings({
  totpEnabled = false,
  username,
}: {
  totpEnabled?: boolean;
  username: string;
}) {
  const { t } = useTranslation("profile");
  const confirm = useConfirm();
  const [codes, setCodes] = useState<string[]>([]);
  const [error, setError] = useState("");
  const withRecentFactor = useRecentFactor(totpEnabled, username, setError);
  const [busy, setBusy] = useState(false);
  const replace = async () => {
    if (busy) {
      return;
    }
    setBusy(true);
    setError("");
    try {
      const result = await confirm({
        title: t("recovery.replace"),
        description: t("recovery.invalidate"),
      });
      if (result.confirmed) {
        const issued = await withRecentFactor(recoveryCodesApi.replace);
        if (issued) {
          setCodes(issued);
        }
      }
    } catch (e) {
      setError(
        needsRecentFactor(e) ? t("recovery.signIn") : t("recovery.failed"),
      );
    } finally {
      setBusy(false);
    }
  };
  return (
    <Stack sx={{ alignItems: "flex-start" }} spacing={1}>
      <Button disabled={busy} onClick={() => void replace()}>
        {t("recovery.replace")}
      </Button>
      {error && <Alert severity="error">{error}</Alert>}
      <RecoveryCodesDialog codes={codes} onClose={() => setCodes([])} />
    </Stack>
  );
}
