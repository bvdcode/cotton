import { needsRecentFactor } from "@shared/api/recoveryCodesApi";
import { useTranslation } from "react-i18next";
import { useState } from "react";
import {
  getApiErrorCode,
  getApiErrorMessage,
  isAxiosError,
} from "../../../shared/api/httpClient";
import { totpApi, type TotpSetup } from "../../../shared/api/totpApi";
import { authApi } from "../../../shared/api/authApi";
import { UserRole, type User } from "../../../features/auth/types";
import {
  TotpStatusIcon,
  EnabledTotpContent,
  DisabledTotpContent,
  DisableTotpDialog,
} from "./TotpSettingsContent";
import { RecoveryCodeSettings } from "./RecoveryCodeSettings";
import { RecoveryCodesDialog } from "./RecoveryCodesDialog";
import { ProfileAccordionCard } from "./ProfileAccordionCard";

interface TotpSettingsCardProps {
  user: User;
  onUserUpdate: (user: User) => void;
}

export const TotpSettingsCard = ({
  user,
  onUserUpdate,
}: TotpSettingsCardProps) => {
  const { t } = useTranslation("profile");
  const [codes, setCodes] = useState<string[]>([]);

  const [totpSetup, setTotpSetup] = useState<TotpSetup | null>(null);
  const [totpLoading, setTotpLoading] = useState(false);
  const [totpConfirmLoading, setTotpConfirmLoading] = useState(false);
  const [totpCode, setTotpCode] = useState("");
  const [totpError, setTotpError] = useState<string | null>(null);
  const [totpSuccess, setTotpSuccess] = useState(false);

  const [disableDialogOpen, setDisableDialogOpen] = useState(false);
  const [disablePassword, setDisablePassword] = useState("");
  const [disablePasswordVisible, setDisablePasswordVisible] = useState(false);
  const [disableLoading, setDisableLoading] = useState(false);
  const [disableError, setDisableError] = useState<string | null>(null);

  const totpEnabled = Boolean(user.isTotpEnabled);
  const description = totpEnabled
    ? t("totp.enabledMessage")
    : t("totp.setup.caption");

  const handleSetupTotp = async () => {
    setTotpError(null);
    setTotpSuccess(false);
    setTotpLoading(true);
    try {
      const setup = await totpApi.setup();
      setTotpSetup(setup);
    } catch (e) {
      setTotpError(resolveTotpSetupError(e, t));
    } finally {
      setTotpLoading(false);
    }
  };

  const resetSetup = () => {
    setTotpSetup(null);
    setTotpCode("");
  };

  const handleConfirmTotp = async () => {
    setTotpError(null);
    setTotpSuccess(false);
    const normalizedTotpCode = totpCode.replace(/\D/g, "").slice(0, 6);
    if (normalizedTotpCode.length < 6) {
      setTotpError(t("totp.errors.codeRequired"));
      return;
    }

    setTotpConfirmLoading(true);
    try {
      const issued = await totpApi.confirm(normalizedTotpCode);
      if (issued?.length) {
        setCodes(issued);
      }
      resetSetup();
      onUserUpdate(await authApi.me());
      setTotpSuccess(true);
    } catch (e) {
      if (
        getApiErrorCode(e) === "sign_in_factors_changed" ||
        needsRecentFactor(e)
      ) {
        resetSetup();
        setTotpError(
          needsRecentFactor(e)
            ? t("recovery.signIn")
            : t("passkeys.errors.factorsChanged"),
        );
        try {
          onUserUpdate(await authApi.me());
        } catch (refreshError) {
          setTotpError(
            getApiErrorMessage(refreshError) ?? t("totp.errors.confirmFailed"),
          );
        }
        return;
      }
      if (isAxiosError(e) && e.response?.status === 400) {
        resetSetup();
      }
      setTotpError(resolveTotpConfirmError(e, t));
    } finally {
      setTotpConfirmLoading(false);
    }
  };

  const handleCopySecret = async () => {
    if (!totpSetup?.secretBase32) {
      return;
    }

    try {
      await navigator.clipboard.writeText(totpSetup.secretBase32);
    } catch {
      // ignore clipboard errors
    }
  };

  const handleOpenDisableDialog = () => {
    setDisablePassword("");
    setDisableError(null);
    setDisablePasswordVisible(false);
    setDisableDialogOpen(true);
  };

  const handleDisableTotp = async () => {
    setDisableError(null);
    if (!disablePassword) {
      setDisableError(t("totp.errors.invalidPassword"));
      return;
    }

    setDisableLoading(true);
    try {
      await totpApi.disable(disablePassword);
      const refreshed = await authApi.me();
      onUserUpdate(refreshed);
      setDisableDialogOpen(false);
      setTotpSuccess(false);
      setTotpError(null);
    } catch (e) {
      setDisableError(resolveTotpDisableError(e, t));
    } finally {
      setDisableLoading(false);
    }
  };

  return (
    <>
      <RecoveryCodesDialog codes={codes} onClose={() => setCodes([])} />
      <ProfileAccordionCard
        id="totp-settings-header"
        ariaControls="totp-settings-content"
        icon={<TotpStatusIcon enabled={totpEnabled} />}
        title={t("totp.sectionTitle")}
        description={description}
        warning={
          user.role === UserRole.Admin && !totpEnabled
            ? t("totp.adminWarning")
            : undefined
        }
      >
        {totpEnabled ? (
          <EnabledTotpContent
            enabledAt={user.totpEnabledAt ?? null}
            failedAttempts={user.totpFailedAttempts ?? 0}
            onDisable={handleOpenDisableDialog}
          />
        ) : (
          <DisabledTotpContent
            totpSetup={totpSetup}
            totpCode={totpCode}
            totpLoading={totpLoading}
            totpConfirmLoading={totpConfirmLoading}
            totpError={totpError}
            totpSuccess={totpSuccess}
            onSetup={handleSetupTotp}
            onTotpCodeChange={setTotpCode}
            onConfirm={handleConfirmTotp}
            onCopySecret={handleCopySecret}
          />
        )}
        {totpEnabled && (
          <RecoveryCodeSettings totpEnabled username={user.username} />
        )}
      </ProfileAccordionCard>
      <DisableTotpDialog
        open={disableDialogOpen}
        password={disablePassword}
        passwordVisible={disablePasswordVisible}
        loading={disableLoading}
        error={disableError}
        onClose={() => setDisableDialogOpen(false)}
        onPasswordChange={setDisablePassword}
        onPasswordVisibilityToggle={() => setDisablePasswordVisible((v) => !v)}
        onConfirm={handleDisableTotp}
      />
    </>
  );
};

type Translate = ReturnType<typeof useTranslation>["t"];

const resolveTotpSetupError = <T,>(error: T, t: Translate) => {
  if (needsRecentFactor(error)) {
    return t("recovery.signIn");
  }
  if (isAxiosError(error) && error.response?.status === 409) {
    return t("totp.errors.alreadyEnabled");
  }

  return getApiErrorMessage(error) ?? t("totp.errors.setupFailed");
};

const resolveTotpConfirmError = <T,>(error: T, t: Translate) => {
  if (isAxiosError(error)) {
    const statusMessage = getConfirmStatusMessage(error.response?.status, t);
    if (statusMessage) {
      return statusMessage;
    }
  }

  return getApiErrorMessage(error) ?? t("totp.errors.confirmFailed");
};

const getConfirmStatusMessage = (status: number | undefined, t: Translate) => {
  switch (status) {
    case 403:
      return t("totp.errors.invalidCode");
    case 400:
      return t("totp.errors.setupNotInitiated");
    case 409:
      return t("totp.errors.alreadyEnabled");
    default:
      return null;
  }
};

const resolveTotpDisableError = <T,>(error: T, t: Translate) => {
  if (needsRecentFactor(error)) {
    return t("recovery.signIn");
  }
  if (isAxiosError(error) && error.response?.status === 403) {
    return t("totp.errors.invalidPassword");
  }

  return getApiErrorMessage(error) ?? t("totp.errors.disableFailed");
};
