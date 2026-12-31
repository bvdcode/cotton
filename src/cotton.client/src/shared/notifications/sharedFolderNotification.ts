import type { NotificationDto } from "../api/notificationsApi";
import { TITLE_KEY_METADATA } from "./renderNotification";

const FOLDER_SHARED_TITLE_KEY = "notifications:server.folderShared.title";

export const getSharedFolderId = ({
  metadata,
}: NotificationDto): string | null =>
  metadata?.[TITLE_KEY_METADATA] === FOLDER_SHARED_TITLE_KEY
    ? (metadata.nodeId ?? null)
    : null;
