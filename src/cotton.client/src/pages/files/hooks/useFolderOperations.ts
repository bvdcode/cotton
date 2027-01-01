import { useState } from "react";
import { useTranslation } from "react-i18next";
import {
  createFolder,
  deleteFolder,
  renameFolder,
} from "../../../shared/store/nodesActions";
import {
  isMountedIn,
  mountSharedFolder,
  unmountSharedFolder,
} from "../../../shared/store/mountedFolders";
import { isAxiosError } from "../../../shared/api/httpClient";
import { toast } from "@shared/ui/notifications";
import { reportClientError } from "@shared/utils/clientDiagnostics";
import { useFolderRenameDeleteOperations } from "../../../shared/hooks/useFolderRenameDeleteOperations";

export const useFolderOperations = (
  currentNodeId: string | null,
  onFolderChanged?: () => void,
) => {
  const { t } = useTranslation(["files", "common", "sharedLinks"]);

  const [isCreatingFolder, setIsCreatingFolder] = useState(false);
  const [newFolderName, setNewFolderName] = useState("");
  const [newFolderParentId, setNewFolderParentId] = useState<string | null>(
    null,
  );

  const renameMountedFolder = async (
    folderId: string,
    parentId: string,
    newName: string,
  ): Promise<boolean> => {
    const name = newName.trim();
    if (name.length === 0) {
      return false;
    }
    try {
      await mountSharedFolder(folderId, parentId, name);
      return true;
    } catch (error) {
      reportClientError("Failed to rename mounted folder", error);
      toast.error(
        t(
          isAxiosError(error) && error.response?.status === 409
            ? "errors.duplicateFolderName"
            : "errors.renameFolderFailed",
        ),
      );
      return false;
    }
  };

  const handleUnmountFolder = async (folderId: string): Promise<void> => {
    try {
      await unmountSharedFolder(folderId);
    } catch (error) {
      reportClientError("Failed to unmount folder", error);
      toast.error(t("sharedLinks:sharedWithMe.mountError"));
    }
  };

  const renameDelete = useFolderRenameDeleteOperations({
    getDeleteDialogContent: (folderName) => ({
      title: t("deleteFolder.confirmTitle", {
        ns: "files",
        name: folderName,
      }),
      description: t("deleteFolder.confirmDescription", { ns: "files" }),
      confirmationText: t("common:actions.delete"),
      cancellationText: t("common:actions.cancel"),
    }),
    renameFolder: async (folderId, newName) => {
      if (currentNodeId && isMountedIn(folderId, currentNodeId)) {
        return await renameMountedFolder(folderId, currentNodeId, newName);
      }
      return await renameFolder(folderId, newName, currentNodeId ?? undefined);
    },
    deleteFolder: async (folderId) => {
      await deleteFolder(folderId, currentNodeId ?? undefined);
      onFolderChanged?.();
    },
    renameErrorMessage: "Failed to rename folder:",
    deleteErrorMessage: "Failed to delete folder:",
  });

  const handleNewFolder = (initialName = "") => {
    setNewFolderParentId(currentNodeId);
    setIsCreatingFolder(true);
    setNewFolderName(initialName);
  };

  const handleConfirmNewFolder = async () => {
    const parentId = newFolderParentId;
    if (!parentId || newFolderName.trim().length === 0) {
      setIsCreatingFolder(false);
      setNewFolderName("");
      setNewFolderParentId(null);
      return;
    }
    await createFolder(parentId, newFolderName.trim());
    onFolderChanged?.();
    setIsCreatingFolder(false);
    setNewFolderName("");
    setNewFolderParentId(null);
  };

  const handleCancelNewFolder = () => {
    setIsCreatingFolder(false);
    setNewFolderName("");
    setNewFolderParentId(null);
  };

  return {
    // Create folder state
    isCreatingFolder,
    newFolderName,
    setNewFolderName,
    newFolderParentId,
    handleNewFolder,
    handleConfirmNewFolder,
    handleCancelNewFolder,

    // Rename folder state
    renamingFolderId: renameDelete.renamingFolderId,
    renamingFolderName: renameDelete.renamingFolderName,
    setRenamingFolderName: renameDelete.setRenamingFolderName,
    handleRenameFolder: renameDelete.handleRenameFolder,
    handleConfirmRename: renameDelete.handleConfirmRename,
    handleCancelRename: renameDelete.handleCancelRename,

    // Delete folder
    handleDeleteFolder: renameDelete.handleDeleteFolder,
    handleUnmountFolder,
  };
};
