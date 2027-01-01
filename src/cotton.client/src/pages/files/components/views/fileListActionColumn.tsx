import React from "react";
import { Box, IconButton } from "@mui/material";
import {
  ContentCut,
  ContentCopy,
  Delete,
  Download,
  Edit,
  FolderOffOutlined,
  History,
  InfoOutlined,
  LockOpenOutlined,
  LockOutlined,
  Restore,
  Share,
  Star,
  StarBorder,
} from "@mui/icons-material";
import type { GridColDef } from "@mui/x-data-grid";
import { ShareOptionsButton } from "@shared/ui/ShareOptionsButton";
import type { PressOrigin, ShareLinkTarget } from "@shared/types/share";
import { getPressOrigin } from "@shared/utils/pressOrigin";
import {
  isFileEncrypted,
  isFolderEncryptionPolicyEnabled,
} from "@shared/crypto";
import { getTileFolderOperations } from "@shared/utils/operationsAdapters";
import type { ColumnOptions, FileListRow } from "./fileListColumnTypes";

type RowActionButton = {
  key: string;
  icon: React.ReactNode;
  title: string;
  onClick: (origin: PressOrigin) => void;
  shareTarget?: ShareLinkTarget;
};

const actionButton = (action: RowActionButton): React.ReactElement => (
  <React.Fragment key={action.key}>
    <IconButton
      size="small"
      onClick={(event) => {
        event.stopPropagation();
        action.onClick(getPressOrigin(event.currentTarget));
      }}
      title={action.title}
    >
      {action.icon}
    </IconButton>
    {action.shareTarget && <ShareOptionsButton target={action.shareTarget} />}
  </React.Fragment>
);

const actionsCell = (
  actions: ReadonlyArray<RowActionButton>,
): React.ReactElement => (
  <Box
    sx={{
      display: "flex",
      alignItems: "center",
      height: "100%",
      width: "100%",
      gap: 0.5,
      justifyContent: "flex-end",
    }}
  >
    {actions.map(actionButton)}
  </Box>
);

type FolderActionOptions = Pick<
  ColumnOptions,
  "labels" | "folderOperations" | "readOnly"
>;

const buildFolderPinAction = (
  row: FileListRow,
  options: FolderActionOptions,
): RowActionButton | null => {
  const operations = options.folderOperations;
  if (!operations.onTogglePin) {
    return null;
  }

  const pinned = operations.isPinned?.(row.id) ?? false;
  return {
    key: "pin",
    icon: pinned ? <Star fontSize="small" /> : <StarBorder fontSize="small" />,
    title: pinned ? options.labels.unpin : options.labels.pin,
    onClick: () => operations.onTogglePin?.(row.id),
  };
};

const buildFolderEncryptionAction = (
  row: FileListRow,
  options: FolderActionOptions,
): RowActionButton | null => {
  const operations = options.folderOperations;
  if (
    !operations.onToggleEncryptionPolicy ||
    row.encryptionPolicy?.inheritedEnabled
  ) {
    return null;
  }

  const enabled =
    row.encryptionPolicy?.explicitEnabled ??
    isFolderEncryptionPolicyEnabled(row.metadata);
  return {
    key: "toggle-encryption",
    icon: enabled ? (
      <LockOpenOutlined fontSize="small" />
    ) : (
      <LockOutlined fontSize="small" />
    ),
    title: enabled
      ? options.labels.disableEncryptionPolicy
      : options.labels.enableEncryptionPolicy,
    onClick: () => operations.onToggleEncryptionPolicy?.(row.id, enabled),
  };
};

const buildFolderActionButtons = (
  row: FileListRow,
  options: FolderActionOptions,
): RowActionButton[] => {
  const tile = row.tile?.kind === "folder" ? row.tile : undefined;
  const operations = getTileFolderOperations(options.folderOperations, tile);
  const actions: RowActionButton[] = [];
  if (operations.onDownload) {
    actions.push({
      key: "download",
      icon: <Download fontSize="small" />,
      title: options.labels.download,
      onClick: () => operations.onDownload?.(row.id, row.name),
    });
  }

  const folder = tile?.node;
  if (operations.onShowInfo && folder) {
    actions.push({
      key: "info",
      icon: <InfoOutlined fontSize="small" />,
      title: options.labels.info,
      onClick: () => operations.onShowInfo?.(folder),
    });
  }

  if (options.readOnly) {
    if (operations.onCopy) {
      actions.push({
        key: "copy",
        icon: <ContentCopy fontSize="small" />,
        title: options.labels.copy,
        onClick: () => operations.onCopy?.(row.id),
      });
    }
    return actions;
  }

  const pinAction = operations.onTogglePin
    ? buildFolderPinAction(row, options)
    : null;
  if (pinAction) {
    actions.push(pinAction);
  }

  if (operations.onStartRename) {
    actions.push({
      key: "rename",
      icon: <Edit fontSize="small" />,
      title: options.labels.rename,
      onClick: () => operations.onStartRename?.(row.id, row.name),
    });
  }
  if (operations.onShare) {
    const shareTarget: ShareLinkTarget = {
      kind: "folder",
      id: row.id,
      name: row.name,
      encrypted: row.encryptionPolicy?.effectiveEnabled ?? false,
    };
    actions.push({
      key: "share",
      icon: <Share fontSize="small" />,
      title: options.labels.share,
      onClick: (origin) => operations.onShare?.(shareTarget, origin),
      shareTarget,
    });
  }
  if (operations.onCopy) {
    actions.push({
      key: "copy",
      icon: <ContentCopy fontSize="small" />,
      title: options.labels.copy,
      onClick: () => operations.onCopy?.(row.id),
    });
  }
  if (operations.onCut) {
    actions.push({
      key: "cut",
      icon: <ContentCut fontSize="small" />,
      title: options.labels.cut,
      onClick: () => operations.onCut?.(row.id),
    });
  }
  const encryptionAction = operations.onToggleEncryptionPolicy
    ? buildFolderEncryptionAction(row, options)
    : null;
  if (encryptionAction) {
    actions.push(encryptionAction);
  }
  if (operations.onRestore) {
    actions.push({
      key: "restore",
      icon: <Restore fontSize="small" />,
      title: options.labels.restore,
      onClick: () => operations.onRestore?.(row.id, row.name),
    });
  }
  if (operations.onDelete) {
    actions.push({
      key: "delete",
      icon: <Delete fontSize="small" />,
      title: options.labels.delete,
      onClick: () => operations.onDelete?.(row.id, row.name),
    });
  }
  if (operations.onUnmount) {
    actions.push({
      key: "unmount",
      icon: <FolderOffOutlined fontSize="small" />,
      title: options.labels.unmount,
      onClick: () => operations.onUnmount?.(row.id),
    });
  }

  return actions;
};

const buildFileActionButtons = (
  row: FileListRow,
  options: Pick<ColumnOptions, "labels" | "fileOperations" | "readOnly">,
): RowActionButton[] => {
  const operations = options.fileOperations;
  const actions: RowActionButton[] = [];
  const fileEncrypted = isFileEncrypted(row.metadata);

  if (operations.onDownload) {
    actions.push({
      key: "download",
      icon: <Download fontSize="small" />,
      title: options.labels.download,
      onClick: () => operations.onDownload?.(row.id, row.name),
    });
  }

  if (operations.onVersions && !options.readOnly) {
    actions.push({
      key: "versions",
      icon: <History fontSize="small" />,
      title: options.labels.versions,
      onClick: () => operations.onVersions?.(row.id, row.name),
    });
  }

  if (options.readOnly) {
    if (operations.onCopy) {
      actions.push({
        key: "copy",
        icon: <ContentCopy fontSize="small" />,
        title: options.labels.copy,
        onClick: () => operations.onCopy?.(row.id),
      });
    }
    return actions;
  }

  if (operations.onShare && !fileEncrypted) {
    const shareTarget: ShareLinkTarget = {
      kind: "file",
      id: row.id,
      name: row.name,
    };
    actions.push({
      key: "share",
      icon: <Share fontSize="small" />,
      title: options.labels.share,
      onClick: (origin) => operations.onShare?.(shareTarget, origin),
      shareTarget,
    });
  }
  if (operations.onStartRename) {
    actions.push({
      key: "rename",
      icon: <Edit fontSize="small" />,
      title: options.labels.rename,
      onClick: () => operations.onStartRename?.(row.id, row.name),
    });
  }
  if (operations.onCopy) {
    actions.push({
      key: "copy",
      icon: <ContentCopy fontSize="small" />,
      title: options.labels.copy,
      onClick: () => operations.onCopy?.(row.id),
    });
  }
  if (operations.onCut) {
    actions.push({
      key: "cut",
      icon: <ContentCut fontSize="small" />,
      title: options.labels.cut,
      onClick: () => operations.onCut?.(row.id),
    });
  }
  if (operations.onRestore) {
    actions.push({
      key: "restore",
      icon: <Restore fontSize="small" />,
      title: options.labels.restore,
      onClick: () => operations.onRestore?.(row.id, row.name),
    });
  }
  if (operations.onDelete) {
    actions.push({
      key: "delete",
      icon: <Delete fontSize="small" />,
      title: options.labels.delete,
      onClick: () => operations.onDelete?.(row.id, row.name),
    });
  }

  return actions;
};

export const createActionsColumn = (
  options: Pick<
    ColumnOptions,
    "labels" | "folderOperations" | "fileOperations" | "readOnly"
  >,
): GridColDef<FileListRow> => ({
  field: "actions",
  headerName: options.labels.actionsTitle,
  minWidth: 376,
  sortable: false,
  filterable: false,
  align: "right",
  headerAlign: "right",
  renderCell: (params) => {
    const row = params.row;
    switch (row.type) {
      case "new-folder":
        return null;
      case "folder":
        return actionsCell(buildFolderActionButtons(row, options));
      case "file":
        return actionsCell(buildFileActionButtons(row, options));
    }
  },
});
