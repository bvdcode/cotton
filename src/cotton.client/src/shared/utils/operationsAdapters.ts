import type {
  FolderOperations,
  FolderTile,
  FileOperations,
} from "@shared/types/FileListViewTypes";
import type { FolderEncryptionPolicyState } from "@shared/crypto";
import type { NodeDto } from "@shared/api/layoutsApi";
import type { ShareHandler } from "@shared/types/share";

export const buildFolderOperations = (
  folderOps: {
    renamingFolderId: string | null;
    renamingFolderName: string;
    setRenamingFolderName: (name: string) => void;
    handleRenameFolder: (folderId: string, currentName: string) => void;
    handleConfirmRename: () => Promise<void>;
    handleCancelRename: () => void;
    handleDeleteFolder: (folderId: string, folderName: string) => Promise<void>;
  },
  onFolderClick: (folderId: string) => void,
  onFolderShare?: ShareHandler,
  onFolderCut?: (folderId: string) => void,
  onToggleEncryptionPolicy?: (
    folderId: string,
    currentlyEnabled: boolean,
  ) => Promise<void> | void,
  getEncryptionPolicyState?: (folder: NodeDto) => FolderEncryptionPolicyState,
  onFolderDownload?: (folderId: string, folderName: string) => Promise<void>,
  onTogglePin?: (folderId: string) => void,
  isPinned?: (folderId: string) => boolean,
): FolderOperations => {
  return {
    isRenaming: (folderId: string) => folderOps.renamingFolderId === folderId,
    getRenamingName: () => folderOps.renamingFolderName,
    onRenamingNameChange: folderOps.setRenamingFolderName,
    onConfirmRename: () => {
      void folderOps.handleConfirmRename();
    },
    onCancelRename: folderOps.handleCancelRename,
    onStartRename: folderOps.handleRenameFolder,
    onDelete: (folderId: string, folderName: string) => {
      void folderOps.handleDeleteFolder(folderId, folderName);
    },
    onDownload: onFolderDownload
      ? (folderId: string, folderName: string) => {
          void onFolderDownload(folderId, folderName);
        }
      : undefined,
    onShare: onFolderShare,
    onCut: onFolderCut,
    onTogglePin,
    isPinned,
    onToggleEncryptionPolicy: onToggleEncryptionPolicy
      ? (folderId, currentlyEnabled) => {
          void onToggleEncryptionPolicy(folderId, currentlyEnabled);
        }
      : undefined,
    getEncryptionPolicyState,
    onClick: onFolderClick,
  };
};

export const buildFileOperations = (
  fileOps: {
    renamingFileId: string | null;
    renamingFileName: string;
    setRenamingFileName: (name: string) => void;
    handleRenameFile: (fileId: string, currentName: string) => void;
    handleConfirmRename: () => Promise<void>;
    handleCancelRename: () => void;
    handleDeleteFile: (fileId: string, fileName: string) => Promise<void>;
  },
  handlers: {
    onDownload?: (fileId: string, fileName: string) => Promise<void>;
    onVersions?: (fileId: string, fileName: string) => void;
    onShare?: ShareHandler;
    onCopy?: (fileId: string) => void;
    onCut?: (fileId: string) => void;
    onClick: (fileId: string, fileName: string, fileSizeBytes?: number) => void;
    onMediaClick?: (fileId: string) => void;
  },
): FileOperations => {
  return {
    isRenaming: (fileId: string) => fileOps.renamingFileId === fileId,
    getRenamingName: () => fileOps.renamingFileName,
    onRenamingNameChange: fileOps.setRenamingFileName,
    onConfirmRename: fileOps.handleConfirmRename,
    onCancelRename: fileOps.handleCancelRename,
    onStartRename: fileOps.handleRenameFile,
    onDelete: (fileId: string, fileName: string) => {
      void fileOps.handleDeleteFile(fileId, fileName);
    },
    onDownload: handlers.onDownload
      ? (fileId: string, fileName: string) => {
          void handlers.onDownload?.(fileId, fileName);
        }
      : undefined,
    onVersions: handlers.onVersions,
    onShare: handlers.onShare,
    onCopy: handlers.onCopy,
    onCut: handlers.onCut,
    onClick: handlers.onClick,
    onMediaClick: handlers.onMediaClick,
  };
};

type MountSensitiveOperations = Pick<
  FolderOperations,
  | "onDelete"
  | "onUnmount"
  | "onShare"
  | "onTogglePin"
  | "onToggleEncryptionPolicy"
>;

export const getTileFolderOperations = <T extends MountSensitiveOperations>(
  operations: T,
  tile: FolderTile | undefined,
): T =>
  tile?.mountedFrom === undefined
    ? { ...operations, onUnmount: undefined }
    : {
        ...operations,
        onDelete: undefined,
        onShare: undefined,
        onTogglePin: undefined,
        onToggleEncryptionPolicy: undefined,
      };
