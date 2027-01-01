import { useCallback, useMemo } from "react";
import {
  ContentCut,
  ContentCopy,
  ContentPaste,
  Delete,
  Download,
  MoreHoriz,
  Share as ShareIcon,
} from "@mui/icons-material";
import type { useConfirm } from "material-ui-confirm";
import type { useTranslation } from "react-i18next";
import type { NodeDto } from "@shared/api/layoutsApi";
import type { FileSelectionState } from "@shared/hooks/useFileSelection";
import { useLongPress } from "@shared/hooks/useLongPress";
import type { FileSystemTile } from "@shared/types/FileListViewTypes";
import { downloadArchive } from "@shared/utils/fileHandlers";
import { getPressOrigin } from "@shared/utils/pressOrigin";
import { useShare } from "@shared/hooks/useShare";
import type { ShareHandler, ShareLinkTarget } from "@shared/types/share";
import type { PageHeaderProps } from "../components/PageHeader";
import { buildSelectionArchiveRequest } from "../filesPageModel";
import { useDeleteSelectedItems } from "./useDeleteSelectedItems";

interface UseFilesSelectionActionsOptions {
  activeCurrentNode: NodeDto | null;
  clipboardCount: number;
  currentFolderEncrypted: boolean;
  currentFolderName?: string | null;
  fileSelection: FileSelectionState;
  handleCutSelection: () => void;
  handleCopySelection: () => void;
  handlePasteHere: () => void;
  loading: boolean;
  nodeId: string | null;
  optimisticDeleteFile: (nodeId: string, fileId: string) => void;
  reloadCurrentNode: () => void;
  showToast: (message: string, variant?: "info" | "error") => void;
  tiles: FileSystemTile[];
  readOnly?: boolean;
  received?: boolean;
  confirm: ReturnType<typeof useConfirm>;
  t: ReturnType<typeof useTranslation>["t"];
}

interface FilesSelectionActions {
  customActionItems: PageHeaderProps["customActionItems"];
  handleDownloadFolder: (folderId: string, folderName: string) => Promise<void>;
  handleShareFolder: ShareHandler;
}

export const useFilesSelectionActions = ({
  activeCurrentNode,
  clipboardCount,
  confirm,
  currentFolderEncrypted,
  currentFolderName,
  fileSelection,
  handleCutSelection,
  handleCopySelection,
  handlePasteHere,
  loading,
  nodeId,
  optimisticDeleteFile,
  reloadCurrentNode,
  showToast,
  t,
  tiles,
  readOnly = false,
  received = false,
}: UseFilesSelectionActionsOptions): FilesSelectionActions => {
  const { share, openShareDialog } = useShare();
  const shareTarget = useMemo<ShareLinkTarget | null>(
    () =>
      activeCurrentNode && {
        kind: "folder",
        id: activeCurrentNode.id,
        name: activeCurrentNode.name,
        encrypted: currentFolderEncrypted,
      },
    [activeCurrentNode, currentFolderEncrypted],
  );
  const shareDisabled = loading || !shareTarget;
  const shareHold = useLongPress((origin) => {
    if (shareTarget) {
      openShareDialog(shareTarget, origin);
    }
  }, shareDisabled || fileSelection.selectionMode);

  const handleDownloadFolder = useCallback(
    async (folderId: string, folderName: string) => {
      try {
        await downloadArchive({
          fileIds: [],
          nodeIds: [folderId],
          archiveName: folderName,
        });
      } catch {
        showToast(t("selection.downloadFailed", { ns: "files" }), "error");
      }
    },
    [showToast, t],
  );

  const handleDownloadSelection = useCallback(async () => {
    const request = buildSelectionArchiveRequest(
      tiles,
      fileSelection.selectedIds,
      currentFolderName,
    );
    if (!request) {
      return;
    }

    try {
      await downloadArchive(request);
      fileSelection.deselectAll();
    } catch {
      showToast(t("selection.downloadFailed", { ns: "files" }), "error");
    }
  }, [currentFolderName, fileSelection, showToast, t, tiles]);

  const handleDeleteSelected = useDeleteSelectedItems({
    nodeId,
    fileSelection,
    tiles,
    confirm,
    t,
    optimisticDeleteFile,
    reloadCurrentNode,
    showToast,
  });

  const customActionItems = useMemo(() => {
    const items: NonNullable<PageHeaderProps["customActionItems"]> = [];

    if (!received && !fileSelection.selectionMode && nodeId) {
      items.push({
        key: "share-current-folder",
        icon: <ShareIcon />,
        title: t("actions.share", { ns: "common" }),
        onClick: (event) => {
          if (shareTarget) {
            share(
              shareTarget,
              event ? getPressOrigin(event.currentTarget) : undefined,
            );
          }
        },
        disabled: shareDisabled,
        hold: {
          ...shareHold,
          icon: <MoreHoriz />,
          title: t("share.options.title", { ns: "files" }),
        },
      });
    }

    if (fileSelection.selectionMode && fileSelection.selectedCount > 0) {
      items.push(
        {
          key: "download-selected",
          icon: <Download />,
          title: t("selection.downloadSelected", { ns: "files" }),
          onClick: () => {
            void handleDownloadSelection();
          },
          disabled: loading,
        },
        {
          key: "copy-selected",
          icon: <ContentCopy />,
          title: t("actions.copy", { ns: "common" }),
          onClick: handleCopySelection,
          disabled: loading,
        },
      );
      if (!readOnly) {
        items.push(
          {
            key: "cut-selected",
            icon: <ContentCut />,
            title: t("move.cut", { ns: "files" }),
            onClick: handleCutSelection,
            disabled: loading,
          },
          {
            key: "delete-selected",
            icon: <Delete />,
            title: t("selection.deleteSelected", { ns: "files" }),
            onClick: () => {
              void handleDeleteSelected();
            },
            disabled: loading,
            color: "error",
          },
        );
      }
    }

    if (!readOnly && clipboardCount > 0 && nodeId) {
      items.push({
        key: "paste-here",
        icon: <ContentPaste />,
        title: t("move.pasteHere", {
          ns: "files",
          count: clipboardCount,
        }),
        onClick: handlePasteHere,
        disabled: loading,
      });
    }

    return items.length > 0 ? items : undefined;
  }, [
    clipboardCount,
    fileSelection.selectedCount,
    fileSelection.selectionMode,
    handleCutSelection,
    handleCopySelection,
    handleDeleteSelected,
    handleDownloadSelection,
    handlePasteHere,
    loading,
    nodeId,
    share,
    shareDisabled,
    shareHold,
    shareTarget,
    t,
    readOnly,
    received,
  ]);

  return useMemo(
    () => ({
      customActionItems,
      handleDownloadFolder,
      handleShareFolder: share,
    }),
    [customActionItems, handleDownloadFolder, share],
  );
};
