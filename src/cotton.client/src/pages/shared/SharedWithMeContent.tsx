import { FolderOutlined, RemoveCircleOutlined } from "@mui/icons-material";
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
import type { NodeUserShareDto } from "@shared/api/layoutsApi";
import {
  useLeaveNodeShareMutation,
  useReceivedNodeSharesQuery,
} from "@shared/api/queries/nodeSharing";
import { destructiveConfirmOptions } from "@shared/ui/confirmOptions";
import { getNodeSharePermissionKey } from "@shared/utils/nodeSharePermission";

export function SharedWithMeContent() {
  const { t, i18n } = useTranslation(["sharedLinks", "files", "common"]);
  const navigate = useNavigate();
  const confirm = useConfirm();
  const query = useReceivedNodeSharesQuery();
  const leave = useLeaveNodeShareMutation();
  const dateFormatter = new Intl.DateTimeFormat(i18n.resolvedLanguage, {
    dateStyle: "long",
  });

  const confirmLeave = async (share: NodeUserShareDto) => {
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
          </ListItem>
        ))}
      </List>
    </>
  );
}
