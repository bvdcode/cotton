import {
  Alert,
  Button,
  Checkbox,
  FormControlLabel,
  FormGroup,
} from "@mui/material";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { useTranslation } from "react-i18next";
import {
  authenticationPolicyApi,
  authenticationPolicyModes,
  getAuthenticationPolicyError,
  type AuthenticationPolicy,
  type AuthenticationPolicyMode,
} from "../../../shared/api/authenticationPolicyApi";
import { queryKeys } from "../../../shared/api/queries/queryKeys";
import { SettingsSection } from "../settings/SettingsSection";

const enrollmentErrorKeys = {
  hardware_key_configuration_required:
    "authenticationPolicy.hardwareConfiguration",
  hardware_key_enrollment_required:
    "authenticationPolicy.errors.hardware_key_enrollment_required",
  mfa_enrollment_required:
    "authenticationPolicy.errors.mfa_enrollment_required",
} as const satisfies Record<
  NonNullable<ReturnType<typeof getAuthenticationPolicyError>>,
  string
>;

export const AuthenticationPolicySettings = () => {
  const { t } = useTranslation("admin");
  const client = useQueryClient();
  const queryKey = queryKeys.admin.authenticationPolicy();
  const { data, isError, isPending } = useQuery({
    queryKey,
    queryFn: authenticationPolicyApi.get,
  });
  const [draft, setDraft] = useState<AuthenticationPolicyMode | null>(null);
  const save = useMutation({
    mutationFn: authenticationPolicyApi.set,
    onSuccess: (_, mode) => {
      client.setQueryData<AuthenticationPolicy>(queryKey, (current) => {
        if (current) {
          return { ...current, mode };
        }
        return current;
      });
      setDraft(null);
    },
  });

  const mode = draft ?? data?.mode ?? authenticationPolicyModes.optional;
  const requiresTwoFactor = mode !== authenticationPolicyModes.optional;
  const requiresHardwareKey = mode === authenticationPolicyModes.hardwareKey;
  const isDirty = data !== undefined && mode !== data.mode;
  const disabled = data === undefined || save.isPending;
  const errorCode = getAuthenticationPolicyError(save.error);
  const selectMode = (next: AuthenticationPolicyMode) => {
    save.reset();
    setDraft(next);
  };

  return (
    <SettingsSection
      title={t("authenticationPolicy.title")}
      status={isPending ? "loading" : save.isPending ? "saving" : "idle"}
      action={
        <Button
          variant="contained"
          disabled={disabled || !isDirty}
          onClick={() => save.mutate(mode)}
        >
          {t("settings.actions.save")}
        </Button>
      }
    >
      <FormGroup>
        <FormControlLabel
          label={t("authenticationPolicy.requireTwoFactor")}
          control={
            <Checkbox
              color="default"
              checked={requiresTwoFactor}
              disabled={disabled}
              onChange={(_, checked) =>
                selectMode(
                  checked
                    ? authenticationPolicyModes.twoFactor
                    : authenticationPolicyModes.optional,
                )
              }
            />
          }
        />
        <FormControlLabel
          label={t("authenticationPolicy.requireHardwareKey")}
          control={
            <Checkbox
              color="default"
              checked={requiresHardwareKey}
              disabled={
                disabled ||
                !requiresTwoFactor ||
                (!data?.hardwareKeyConfigured && !requiresHardwareKey)
              }
              onChange={(_, checked) =>
                selectMode(
                  checked
                    ? authenticationPolicyModes.hardwareKey
                    : authenticationPolicyModes.twoFactor,
                )
              }
            />
          }
        />
      </FormGroup>
      {isError && (
        <Alert severity="error">{t("settings.errors.loadFailed")}</Alert>
      )}
      {save.isError && (
        <Alert severity="error">
          {errorCode === null
            ? t("settings.errors.saveFailed")
            : t(enrollmentErrorKeys[errorCode])}
        </Alert>
      )}
      {requiresTwoFactor && data && !data.hardwareKeyConfigured && (
        <Alert severity="info">
          {t("authenticationPolicy.hardwareConfiguration")}
        </Alert>
      )}
      {requiresTwoFactor && (
        <Alert severity="info">{t("authenticationPolicy.accessChanges")}</Alert>
      )}
    </SettingsSection>
  );
};
