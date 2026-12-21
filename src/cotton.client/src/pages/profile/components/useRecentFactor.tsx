import { TextField } from "@mui/material";
import { useConfirm } from "material-ui-confirm";
import { useTranslation } from "react-i18next";
import { isAxiosError } from "@shared/api/httpClient";
import { needsRecentFactor } from "@shared/api/recoveryCodesApi";
import { totpApi } from "@shared/api/totpApi";
import { getTotpErrorKey } from "../../login/loginUtils";

export function useRecentFactor(
  totpEnabled: boolean,
  setError: (message: string) => void,
) {
  const confirm = useConfirm();
  const { t } = useTranslation(["profile", "login", "common"]);

  return async function withRecentFactor<T>(action: () => Promise<T>) {
    try {
      return await action();
    } catch (error) {
      if (!totpEnabled || !needsRecentFactor(error)) {
        throw error;
      }
    }

    let code = "";
    const caption = t("totp.confirm.caption");
    const { confirmed } = await confirm({
      title: t("totp.sectionTitle"),
      confirmationText: t("totp.confirm.button"),
      cancellationText: t("common:actions.cancel"),
      content: (
        <TextField
          autoFocus
          fullWidth
          autoComplete="one-time-code"
          helperText={caption}
          slotProps={{
            htmlInput: { inputMode: "numeric", "aria-label": caption },
          }}
          onChange={(event) => {
            code = event.target.value.replace(/\s/g, "");
          }}
        />
      ),
    });
    if (!confirmed) {
      return;
    }
    if (!/^\d{6}$/.test(code)) {
      setError(t("totp.errors.codeRequired"));
      return;
    }
    try {
      await totpApi.verify(code);
    } catch (error) {
      const key = isAxiosError<{ code?: string }>(error)
        ? getTotpErrorKey(error.response)
        : null;
      setError(key ? t(key, { ns: "login" }) : t("totp.errors.confirmFailed"));
      return;
    }
    return action();
  };
}
