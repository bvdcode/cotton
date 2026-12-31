import {
  Box,
  ListItem,
  ListItemButton,
  ListItemText,
  Typography,
} from "@mui/material";
import { useConfirm } from "material-ui-confirm";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router-dom";
import type { NotificationDto } from "@shared/api/notificationsApi";
import { renderNotificationText } from "@shared/notifications/renderNotification";
import { getSharedFolderId } from "@shared/notifications/sharedFolderNotification";
import { reportClientDebug } from "@shared/utils/clientDiagnostics";
import { formatTimeAgo } from "@shared/utils/formatTimeAgo";

interface NotificationListItemProps {
  notification: NotificationDto;
  onRead: (id: string) => void;
  onNavigate: () => void;
}

export const NotificationListItem = ({
  notification,
  onRead,
  onNavigate,
}: NotificationListItemProps) => {
  const { t } = useTranslation(["notifications", "common"]);
  const confirm = useConfirm();
  const navigate = useNavigate();
  const rendered = renderNotificationText(notification, t);
  const sharedFolderId = getSharedFolderId(notification);

  const markAsRead = () => {
    if (!notification.readAt) {
      onRead(notification.id);
    }
  };

  const showDetails = async () => {
    try {
      const result = await confirm({
        title: rendered.title,
        description: rendered.content ? (
          <Typography
            variant="body2"
            sx={{ color: "text.secondary", whiteSpace: "pre-line" }}
          >
            {rendered.content}
          </Typography>
        ) : undefined,
        hideCancelButton: true,
        confirmationText: t("common:ok"),
      });

      if (result?.confirmed) {
        markAsRead();
      }
    } catch (err) {
      reportClientDebug("notification confirm failed", err);
    }
  };

  const handleClick = () => {
    if (sharedFolderId) {
      markAsRead();
      onNavigate();
      navigate(`/files/${sharedFolderId}`);
      return;
    }
    void showDetails();
  };

  return (
    <ListItem
      disablePadding
      onMouseEnter={markAsRead}
      sx={{
        borderBottom: "1px solid",
        borderColor: "divider",
        "&:last-of-type": { borderBottom: 0 },
        bgcolor: notification.readAt ? "transparent" : "action.selected",
      }}
    >
      <ListItemButton onClick={handleClick} sx={{ px: 2, py: 1 }}>
        <ListItemText
          primary={
            <Box
              sx={{
                display: "flex",
                alignItems: "center",
                gap: 1,
                minWidth: 0,
              }}
            >
              <Typography
                variant="body2"
                noWrap
                sx={{
                  fontWeight: notification.readAt ? 400 : 600,
                  flex: 1,
                  minWidth: 0,
                }}
              >
                {rendered.title}
              </Typography>
              <Typography
                variant="caption"
                sx={{
                  color: notification.readAt
                    ? "text.secondary"
                    : "text.primary",
                  flexShrink: 0,
                  whiteSpace: "nowrap",
                }}
              >
                {formatTimeAgo(notification.createdAt, t)}
              </Typography>
            </Box>
          }
          secondary={
            rendered.content ? (
              <Typography
                variant="caption"
                sx={{
                  color: "text.secondary",
                  display: "-webkit-box",
                  WebkitLineClamp: 2,
                  WebkitBoxOrient: "vertical",
                  overflow: "hidden",
                }}
              >
                {rendered.content}
              </Typography>
            ) : null
          }
        />
      </ListItemButton>
    </ListItem>
  );
};
