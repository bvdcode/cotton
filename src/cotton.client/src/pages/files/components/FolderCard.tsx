import {
  ContentCut,
  ContentCopy,
  Delete,
  Download,
  Edit,
  FolderOffOutlined,
  InfoOutlined,
  LockOpenOutlined,
  LockOutlined,
  Restore,
  Share,
  Star,
  StarBorder,
} from "@mui/icons-material";
import { useMemo } from "react";
import { useTranslation } from "react-i18next";
import type { ShareHandler, ShareLinkTarget } from "@shared/types/share";
import type { NodeDto } from "../../../shared/api/layoutsApi";
import {
  isFolderEncryptionPolicyEnabled,
  type FolderEncryptionPolicyState,
} from "../../../shared/crypto";
import { RenamableItemCard } from "./RenamableItemCard";
import { useCachedFolderSize } from "@shared/api/queries/folderInfo";
import { formatBytes } from "@shared/utils/formatBytes";
import { getFolderIcon, getMountedFolderIcon } from "@shared/utils/icons";

interface FolderCardProps {
  folder: NodeDto;
  cornerAdornment?: React.ReactNode;
  mountedFrom?: string;
  isRenaming: boolean;
  renamingName: string;
  onRenamingNameChange: (name: string) => void;
  onConfirmRename?: () => void;
  onCancelRename?: () => void;
  onStartRename?: () => void;
  onRestore?: () => void;
  onDelete?: () => void;
  onUnmount?: () => void;
  onDownload?: () => void;
  onShare?: ShareHandler;
  onCut?: () => void;
  onCopy?: () => void;
  onTogglePin?: () => void;
  onShowInfo?: () => void;
  isPinned?: boolean;
  onToggleEncryptionPolicy?: () => void;
  encryptionPolicy?: FolderEncryptionPolicyState;
  onClick: (event?: React.SyntheticEvent) => void;
  variant?: "default" | "squareTile";
  readOnly?: boolean;
}

type FolderAction = NonNullable<
  React.ComponentProps<typeof RenamableItemCard>["actions"]
>[number];

type FolderActionOptions = Pick<
  FolderCardProps,
  | "folder"
  | "onCut"
  | "onCopy"
  | "onDelete"
  | "onUnmount"
  | "onDownload"
  | "onRestore"
  | "onShare"
  | "onStartRename"
  | "onTogglePin"
  | "onShowInfo"
  | "onToggleEncryptionPolicy"
  | "readOnly"
> & {
  encryptionPolicyInherited: boolean;
  explicitEncryptionPolicyEnabled: boolean;
  isPinned: boolean;
  t: ReturnType<typeof useTranslation>["t"];
};

const buildFolderActions = (options: FolderActionOptions): FolderAction[] => {
  const actions: FolderAction[] = [];
  addDownloadAction(actions, options);
  if (options.onShowInfo) {
    actions.push({
      icon: <InfoOutlined />,
      onClick: options.onShowInfo,
      tooltip: options.t("files:folderInfo.action"),
    });
  }
  if (options.readOnly) {
    if (options.onCopy) {
      actions.push({
        icon: <ContentCopy />,
        onClick: options.onCopy,
        tooltip: options.t("common:actions.copy"),
      });
    }
    return actions;
  }

  addPinAction(actions, options);
  addShareAction(actions, options);
  addRenameAction(actions, options);
  if (options.onCopy) {
    actions.push({
      icon: <ContentCopy />,
      onClick: options.onCopy,
      tooltip: options.t("common:actions.copy"),
    });
  }
  addCutAction(actions, options);
  addEncryptionPolicyAction(actions, options);
  addRestoreAction(actions, options);
  addDeleteAction(actions, options);
  addUnmountAction(actions, options);
  return actions;
};

const addPinAction = (
  actions: FolderAction[],
  options: FolderActionOptions,
) => {
  if (options.onTogglePin) {
    actions.push({
      icon: options.isPinned ? <Star /> : <StarBorder />,
      onClick: options.onTogglePin,
      tooltip: options.isPinned
        ? options.t("home:dashboard.pinnedFolders.unpin")
        : options.t("home:dashboard.pinnedFolders.pin"),
    });
  }
};

const addDownloadAction = (
  actions: FolderAction[],
  options: FolderActionOptions,
) => {
  if (options.onDownload) {
    actions.push({
      icon: <Download />,
      onClick: options.onDownload,
      tooltip: options.t("common:actions.download"),
    });
  }
};

const addShareAction = (
  actions: FolderAction[],
  options: FolderActionOptions,
) => {
  const { onShare } = options;
  if (onShare) {
    const shareTarget: ShareLinkTarget = {
      kind: "folder",
      id: options.folder.id,
      name: options.folder.name,
      encrypted:
        options.encryptionPolicyInherited ||
        options.explicitEncryptionPolicyEnabled,
    };
    actions.push({
      icon: <Share />,
      onClick: (origin) => onShare(shareTarget, origin),
      tooltip: options.t("common:actions.share"),
      shareTarget,
    });
  }
};

const addRenameAction = (
  actions: FolderAction[],
  options: FolderActionOptions,
) => {
  if (options.onStartRename) {
    actions.push({
      icon: <Edit />,
      onClick: options.onStartRename,
      tooltip: options.t("common:actions.rename"),
    });
  }
};

const addCutAction = (
  actions: FolderAction[],
  options: FolderActionOptions,
) => {
  if (options.onCut) {
    actions.push({
      icon: <ContentCut />,
      onClick: options.onCut,
      tooltip: options.t("files:move.cut"),
    });
  }
};

const addEncryptionPolicyAction = (
  actions: FolderAction[],
  options: FolderActionOptions,
) => {
  if (!options.onToggleEncryptionPolicy || options.encryptionPolicyInherited) {
    return;
  }

  actions.push({
    icon: options.explicitEncryptionPolicyEnabled ? (
      <LockOpenOutlined />
    ) : (
      <LockOutlined />
    ),
    onClick: options.onToggleEncryptionPolicy,
    tooltip: options.explicitEncryptionPolicyEnabled
      ? options.t("files:clientEncryption.disablePolicy")
      : options.t("files:clientEncryption.enablePolicy"),
  });
};

const addRestoreAction = (
  actions: FolderAction[],
  options: FolderActionOptions,
) => {
  if (options.onRestore) {
    actions.push({
      icon: <Restore />,
      onClick: options.onRestore,
      tooltip: options.t("common:actions.restore"),
    });
  }
};

const addDeleteAction = (
  actions: FolderAction[],
  options: FolderActionOptions,
) => {
  if (options.onDelete) {
    actions.push({
      icon: <Delete />,
      onClick: options.onDelete,
      tooltip: options.t("common:actions.delete"),
    });
  }
};

const addUnmountAction = (
  actions: FolderAction[],
  options: FolderActionOptions,
) => {
  if (options.onUnmount) {
    actions.push({
      icon: <FolderOffOutlined />,
      onClick: options.onUnmount,
      tooltip: options.t("sharedLinks:sharedWithMe.unmount"),
    });
  }
};

export const FolderCard = ({
  folder,
  cornerAdornment,
  mountedFrom,
  isRenaming,
  renamingName,
  onRenamingNameChange,
  onConfirmRename,
  onCancelRename,
  onStartRename,
  onRestore,
  onDelete,
  onUnmount,
  onDownload,
  onShare,
  onCut,
  onCopy,
  onTogglePin,
  onShowInfo,
  isPinned = false,
  onToggleEncryptionPolicy,
  encryptionPolicy,
  onClick,
  variant = "default",
  readOnly = false,
}: FolderCardProps) => {
  const { t, i18n } = useTranslation(["files", "common", "sharedLinks"]);
  const size = useCachedFolderSize(folder.id);
  const explicitEncryptionPolicyEnabled =
    encryptionPolicy?.explicitEnabled ??
    isFolderEncryptionPolicyEnabled(folder.metadata);
  const encryptionPolicyInherited = encryptionPolicy?.inheritedEnabled ?? false;

  const actions = useMemo(
    () =>
      buildFolderActions({
        folder,
        encryptionPolicyInherited,
        explicitEncryptionPolicyEnabled,
        onCut,
        onCopy,
        onDelete,
        onUnmount,
        onDownload,
        onRestore,
        onShare,
        onStartRename,
        onTogglePin,
        onShowInfo,
        onToggleEncryptionPolicy,
        readOnly,
        t,
        isPinned,
      }),
    [
      folder,
      encryptionPolicyInherited,
      explicitEncryptionPolicyEnabled,
      onCut,
      onCopy,
      onDelete,
      onUnmount,
      onDownload,
      onRestore,
      onShare,
      onStartRename,
      onTogglePin,
      onShowInfo,
      onToggleEncryptionPolicy,
      readOnly,
      t,
      isPinned,
    ],
  );

  const icon =
    mountedFrom === undefined
      ? getFolderIcon()
      : getMountedFolderIcon(
          t("sharedLinks:sharedWithMe.ownerLine", { owner: mountedFrom }),
        );

  return (
    <RenamableItemCard
      icon={icon}
      renamingIcon={icon}
      title={folder.name}
      cornerAdornment={cornerAdornment}
      subtitle={new Date(folder.createdAt).toLocaleDateString(
        i18n?.resolvedLanguage,
      )}
      subtitleEnd={size === undefined ? undefined : formatBytes(size)}
      onClick={onClick}
      variant={variant}
      actions={actions}
      isRenaming={isRenaming}
      renamingValue={renamingName}
      onRenamingValueChange={onRenamingNameChange}
      onConfirmRename={onConfirmRename ?? (() => {})}
      onCancelRename={onCancelRename ?? (() => {})}
      placeholder={t("actions.folderNamePlaceholder")}
    />
  );
};
