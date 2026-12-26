import { Box, Stack } from "@mui/material";
import { useAuth } from "../../features/auth";
import {
  UserInfoCard,
  AppearanceSettingsCard,
  TotpSettingsCard,
  SessionsCard,
  WebDavTokenCard,
  ShareLinkSettingsCard,
  EditProfileCard,
  ClientEncryptionCard,
  PasskeysCard,
  ConnectedAccountsCard,
} from "./components";
import { ChangePasswordCard } from "./components/ChangePasswordCard";
import { useTranslation } from "react-i18next";
import { usePageTitle } from "../../shared/hooks/usePageTitle";

export const SettingsPage = () => {
  const { user, setAuthenticated } = useAuth();
  const { t: tRoutes } = useTranslation("routes");

  usePageTitle(tRoutes("settings"));

  if (!user) {
    return null;
  }

  const handleUserUpdate = (updatedUser: typeof user) => {
    setAuthenticated(true, updatedUser);
  };

  return (
    <Box
      sx={{
        pt: {
          xs: 1,
          md: 3,
        },

        pb: {
          xs: 2,
          md: 3,
        },

        width: "100%",
        display: "flex",
        justifyContent: "center",
      }}
    >
      <Stack
        spacing={{ xs: 2, sm: 3 }}
        sx={{
          width: "100%",
          maxWidth: 800,
        }}
      >
        <UserInfoCard user={user} onUserUpdate={handleUserUpdate} />
        <EditProfileCard user={user} onUserUpdate={handleUserUpdate} />
        <AppearanceSettingsCard />
        <TotpSettingsCard user={user} onUserUpdate={handleUserUpdate} />
        <PasskeysCard
          username={user.username}
          totpEnabled={Boolean(user.isTotpEnabled)}
        />
        <ConnectedAccountsCard />
        <ClientEncryptionCard user={user} onUserUpdate={handleUserUpdate} />
        <SessionsCard />
        <ShareLinkSettingsCard />
        <ChangePasswordCard />
        <WebDavTokenCard />
      </Stack>
    </Box>
  );
};
