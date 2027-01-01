import {
  CreateNewFolderOutlined,
  FolderOffOutlined,
  FolderOutlined,
  RemoveCircleOutlined,
} from "@mui/icons-material";
import {
  Alert,
  Button,
  CircularProgress,
  IconButton,
  List,
  ListItem,
  ListItemButton,
  Stack,
  Tooltip,
  Typography,
} from "@mui/material";
import { useConfirm } from "material-ui-confirm";
import { useNavigate } from "react-router-dom";
import { useTranslation } from "react-i18next";
import { useState } from "react";
import type { ReceivedNodeShareDto } from "@shared/api/layoutsApi";
import {
  useLeaveNodeShareMutation,
  useReceivedNodeSharesQuery,
} from "@shared/api/queries/nodeSharing";
import {
  mountSharedFolder,
  unmountSharedFolder,
} from "@shared/store/mountedFolders";
import { FolderPickerDialog } from "@shared/ui/FolderPickerDialog";
import { reportClientError } from "@shared/utils/clientDiagnostics";
import { destructiveConfirmOptions } from "@shared/ui/confirmOptions";
import { getNodeSharePermissionKey } from "@shared/utils/nodeSharePermission";

export function SharedWithMeContent() {
  const { t, i18n } = useTranslation(["sharedLinks", "files", "common"]);
  const navigate = useNavigate();
  const confirm = useConfirm();
  const query = useReceivedNodeSharesQuery();
  const leave = useLeaveNodeShareMutation();
  const [mounting, setMounting] = useState<ReceivedNodeShareDto | null>(null);
  const [moving, setMoving] = useState(false);
  const [mountFailed, setMountFailed] = useState(false);
  const dateFormatter = new Intl.DateTimeFormat(i18n.resolvedLanguage, {
    dateStyle: "long",
  });

  const mountLabel = (share: ReceivedNodeShareDto) =>
    t(share.mountParentId ? "sharedWithMe.unmount" : "sharedWithMe.mount");

  const changePlace = async (change: Promise<void>) => {
    setMoving(true);
    setMountFailed(false);
    try {
      await change;
    } catch (error) {
      reportClientError("Failed to change the place of a shared folder", error);
      setMountFailed(true);
    } finally {
      setMoving(false);
    }
  };

  const confirmLeave = async (share: ReceivedNodeShareDto) => {
    const result = await confirm({
      ...destructiveConfirmOptions,
      title: t("sharedWithMe.leaveTitle"),
      description: t("sharedWithMe.leaveConfirm", { name: share.nodeName }),
      confirmationText: t("sharedWithMe.leave"),
      cancellationText: t("common:actions.cancel"),
    });
    if (result.confirmed) {
      leave.mutate(share);
    }
  };

  if (query.isPending) {
    return <CircularProgress aria-label={t("tabs.sharedWithMe")} size={24} />;
  }
  if (query.isError) {
    return (
      <Alert
        severity="error"
        action={
          <Button color="inherit" onClick={() => void query.refetch()}>
            {t("common:actions.retry")}
          </Button>
        }
      >
        {t("sharedWithMe.loadError")}
      </Alert>
    );
  }
  if (query.data.length === 0) {
    return (
      <Typography color="text.secondary">{t("sharedWithMe.empty")}</Typography>
    );
  }

  return (
    <>
      {leave.isError && (
        <Alert severity="error">{t("sharedWithMe.leaveError")}</Alert>
      )}
      {mountFailed && (
        <Alert severity="error">{t("sharedWithMe.mountError")}</Alert>
      )}
      {mounting && (
        <FolderPickerDialog
          title={t("sharedWithMe.mount")}
          onClose={() => setMounting(null)}
          onSelect={(folder) =>
            void changePlace(mountSharedFolder(mounting.nodeId, folder.id))
          }
        />
      )}
      <List disablePadding aria-label={t("tabs.sharedWithMe")}>
        {query.data.map((share, index) => (
          <ListItem
            key={share.id}
            divider={index < query.data.length - 1}
            disableGutters
            sx={{ gap: 1.5, py: 1.5 }}
          >
            <ListItemButton onClick={() => navigate(`/files/${share.nodeId}`)}>
              <FolderOutlined color="action" />
              <Stack sx={{ flex: 1, minWidth: 0, ml: 1.5 }}>
                <Typography noWrap title={share.nodeName}>
                  {share.nodeName}
                </Typography>
                <Typography
                  variant="body2"
                  color="text.secondary"
                  sx={{ overflowWrap: "anywhere" }}
                >
                  {[
                    t("sharedWithMe.ownerLine", { owner: share.ownerUsername }),
                    t(getNodeSharePermissionKey(share.permission)),
                  ].join(" · ")}
                </Typography>
                <Typography variant="body2" color="text.secondary">
                  {t("sharedWithMe.sharedAt", {
                    date: dateFormatter.format(Date.parse(share.createdAt)),
                  })}
                </Typography>
              </Stack>
            </ListItemButton>
            <Stack direction={{ xs: "column", sm: "row" }}>
              <Tooltip title={mountLabel(share)}>
                <span>
                  <IconButton
                    aria-label={`${mountLabel(share)}: ${share.nodeName}`}
                    disabled={moving}
                    onClick={() => {
                      if (share.mountParentId) {
                        void changePlace(unmountSharedFolder(share.nodeId));
                      } else {
                        setMounting(share);
                      }
                    }}
                  >
                    {share.mountParentId ? (
                      <FolderOffOutlined />
                    ) : (
                      <CreateNewFolderOutlined />
                    )}
                  </IconButton>
                </span>
              </Tooltip>
              <Tooltip title={t("sharedWithMe.leave")}>
                <span>
                  <IconButton
                    aria-label={t("sharedWithMe.leaveFor", {
                      name: share.nodeName,
                    })}
                    disabled={leave.isPending}
                    onClick={() => void confirmLeave(share)}
                  >
                    <RemoveCircleOutlined />
                  </IconButton>
                </span>
              </Tooltip>
            </Stack>
          </ListItem>
        ))}
      </List>
    </>
  );
}
