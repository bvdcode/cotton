import { Box, Button, TextField, Alert } from "@mui/material";
import { useTranslation } from "react-i18next";
import { useState, useCallback, type FormEvent } from "react";
import { useSearchParams, useNavigate } from "react-router-dom";
import { authApi } from "../../shared/api/authApi";
import { getApiErrorMessage, isAxiosError } from "../../shared/api/httpClient";
import { AuthActionShell } from "../../shared/ui/AuthActionShell";

export const ResetPasswordPage = () => {
  const { t } = useTranslation("resetPassword");
  const { t: tCommon } = useTranslation("common");
  const [searchParams] = useSearchParams();
  const navigate = useNavigate();
  const token = searchParams.get("token") ?? "";

  const [newPassword, setNewPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [success, setSuccess] = useState(false);

  const handleSubmit = useCallback(
    async (e: FormEvent) => {
      e.preventDefault();
      setError("");

      if (newPassword !== confirmPassword) {
        setError(t("errors.mismatch"));
        return;
      }

      if (!token) {
        setError(t("errors.invalidToken"));
        return;
      }

      setLoading(true);
      try {
        await authApi.resetPassword(token, newPassword);
        setSuccess(true);
      } catch (err) {
        if (isAxiosError(err)) {
          const status = err.response?.status;
          if (status === 400) {
            setError(t("errors.invalidToken"));
            return;
          }
        }

        setError(getApiErrorMessage(err) ?? t("errors.failed"));
      } finally {
        setLoading(false);
      }
    },
    [newPassword, confirmPassword, token, t],
  );

  const handleGoToLogin = useCallback(() => {
    navigate("/login");
  }, [navigate]);

  return (
    <AuthActionShell title={t("title")} logoAlt={tCommon("app.logoAlt")}>
      {success ? (
        <Box>
          <Alert severity="success" sx={{ mt: 2 }}>
            {t("success")}
          </Alert>
          <Button
            variant="contained"
            color="primary"
            fullWidth
            onClick={handleGoToLogin}
            sx={{ mt: 3 }}
          >
            {t("goToLogin")}
          </Button>
        </Box>
      ) : (
        <Box component="form" onSubmit={handleSubmit} noValidate>
          <TextField
            fullWidth
            label={t("newPassword")}
            type="password"
            name="new-password"
            autoComplete="new-password"
            margin="normal"
            variant="outlined"
            value={newPassword}
            onChange={(e) => setNewPassword(e.target.value)}
            disabled={loading}
          />
          <TextField
            fullWidth
            label={t("confirmPassword")}
            type="password"
            name="confirm-password"
            autoComplete="new-password"
            margin="normal"
            variant="outlined"
            value={confirmPassword}
            onChange={(e) => setConfirmPassword(e.target.value)}
            disabled={loading}
          />
          {error && (
            <Alert severity="error" sx={{ mt: 2 }}>
              {error}
            </Alert>
          )}
          <Button
            type="submit"
            variant="contained"
            color="primary"
            disabled={loading || !newPassword || !confirmPassword}
            fullWidth
            sx={{ mt: 3 }}
          >
            {loading ? t("submitting") : t("submit")}
          </Button>
        </Box>
      )}
    </AuthActionShell>
  );
};
