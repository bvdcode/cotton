import type { ShareHandler } from "./share";
import type { NodeDto } from "../api/layoutsApi";
import type { GridFilterModel, GridSortModel } from "@mui/x-data-grid";
import type { NodeFileManifestDto } from "../api/nodesApi";
import type { SharedNodeFileDto } from "../api/sharedFoldersApi";
import type { FolderEncryptionPolicyState } from "../crypto";
import type { MoveClipboardItem } from "../store/moveClipboardStore";

export type FileListFileDto = NodeFileManifestDto | SharedNodeFileDto;

export interface FileBreadcrumb {
  id: string;
  name: string;
}

export interface FileListStats {
  folders: number;
  files: number;
  sizeBytes: number;
}

export interface FileSizeEntry {
  sizeBytes?: number;
}

/**
 * Represents a folder tile in the file list view
 */
export interface FolderTile {
  kind: "folder";
  node: NodeDto;
  mountedFrom?: string;
  path?: string;
}

/**
 * Represents a file tile in the file list view
 */
export interface FileTile {
  kind: "file";
  file: FileListFileDto;
  path?: string;
  containerPath?: string;
}

export interface GoToFileLocationTarget {
  nodeId?: string;
  containerPath?: string;
}

/**
 * Union type for all tile types
 */
export type FileSystemTile = FolderTile | FileTile;

/**
 * Actions that can be performed on a file
 */
export interface FileAction {
  icon: React.ReactNode;
  onClick: () => void;
  tooltip: string;
}

/**
 * Props for folder operation handlers
 */
export interface FolderOperations {
  isRenaming: (folderId: string) => boolean;
  getRenamingName: () => string;
  onRenamingNameChange: (name: string) => void;
  onConfirmRename?: () => void;
  onCancelRename?: () => void;
  onStartRename?: (folderId: string, name: string) => void;
  onRestore?: (folderId: string, name: string) => void;
  onDelete?: (folderId: string, name: string) => void;
  onUnmount?: (folderId: string) => void;
  onDownload?: (folderId: string, name: string) => void;
  onShare?: ShareHandler;
  onCopy?: (folderId: string) => void;
  onCut?: (folderId: string) => void;
  onTogglePin?: (folderId: string) => void;
  onShowInfo?: (folder: NodeDto) => void;
  isPinned?: (folderId: string) => boolean;
  onToggleEncryptionPolicy?: (
    folderId: string,
    currentlyEnabled: boolean,
  ) => void;
  getEncryptionPolicyState?: (folder: NodeDto) => FolderEncryptionPolicyState;
  onClick: (folderId: string) => void;
}

/**
 * Props for file operation handlers
 */
export interface FileOperations {
  isRenaming: (fileId: string) => boolean;
  getRenamingName: () => string;
  onRenamingNameChange: (name: string) => void;
  onConfirmRename?: () => Promise<void>;
  onCancelRename?: () => void;
  onStartRename?: (fileId: string, name: string) => void;
  onRestore?: (fileId: string, name: string) => void;
  onDelete?: (fileId: string, name: string) => void;
  onDownload?: (fileId: string, name: string) => void;
  onVersions?: (fileId: string, name: string) => void;
  onShare?: ShareHandler;
  onCopy?: (fileId: string) => void;
  onCut?: (fileId: string) => void;
  onClick: (fileId: string, name: string, sizeBytes?: number) => void;
  onMediaClick?: (fileId: string) => void;
}

/**
 * Pagination props for list views with server-side pagination
 */
export interface PaginationProps {
  mode?: "client" | "server";
  query?: {
    sortModel: GridSortModel;
    filterModel: GridFilterModel;
    onSortModelChange: (model: GridSortModel) => void;
    onFilterModelChange: (model: GridFilterModel) => void;
    namesEnabled: boolean;
  };
  model?: { page: number; pageSize: number };
  /**
   * Total number of items across all pages
   */
  totalCount: number;

  /**
   * Handler for pagination model change (page and pageSize)
   */
  onPaginationModelChange: (model: { page: number; pageSize: number }) => void;

  /**
   * Whether data is currently loading
   */
  loading?: boolean;
}

export type TilesSize = "small" | "medium" | "large";

export interface ListViewColumnFlex {
  name: number;
  location: number;
}

/**
 * Interface for file list view components.
 */
export interface IFileListView {
  /**
   * Array of file system items (folders and files) to display
   */
  tiles: FileSystemTile[];

  /**
   * Operations available for folders
   */
  folderOperations: FolderOperations;

  /**
   * Operations available for files
   */
  fileOperations: FileOperations;

  /**
   * Optional handler for keyboard-driven "go up" navigation.
   * Used in tiles mode for Backspace behavior.
   */
  onNavigateBack?: () => void;

  /**
   * When true, the view must not expose write actions (rename/delete/share/create).
   * Intended for public/shared browsing.
   */
  readOnly?: boolean;

  /**
   * Optional handler for navigating to a file's containing folder.
   * Used by Search results to jump to the node where a file is located.
   */
  onGoToFileLocation?: (target: GoToFileLocationTarget) => void;

  /**
   * Optional list-view column flex configuration.
   * Used to adjust Name/Location proportions on specific pages (e.g. Search).
   */
  listColumnFlex?: ListViewColumnFlex;

  /**
   * Whether a new folder is being created in this view
   */
  isCreatingFolder: boolean;

  /**
   * Name of the new folder being created
   */
  newFolderName: string;

  /**
   * Handler for new folder name change
   */
  onNewFolderNameChange: (name: string) => void;

  /**
   * Handler to confirm creating a new folder
   */
  onConfirmNewFolder: () => Promise<void>;

  /**
   * Handler to cancel creating a new folder
   */
  onCancelNewFolder: () => void;

  /**
   * Placeholder text for folder name input
   */
  folderNamePlaceholder: string;

  /**
   * Placeholder text for file rename input
   */
  fileNamePlaceholder: string;

  /**
   * Optional empty-state text for Tiles view
   */
  emptyStateText?: string;

  /**
   * Optional pagination props for List view (not used in Tiles view)
   */
  pagination?: PaginationProps;
  onLoadMore?: () => void;

  /**
   * Optional tile size for Tiles view.
   * Defaults to "medium" when not provided.
   */
  tileSize?: TilesSize;

  /**
   * Whether to use auto height for rows (DataGrid built-in feature)
   * When true, rows will adjust height based on content
   * When false (default), uses fixed height with pagination
   */
  autoHeight?: boolean;

  /**
   * Whether the data is currently loading
   */
  loading?: boolean;

  /**
   * Loading title text
   */
  loadingTitle?: string;

  /**
   * Loading caption text
   */
  loadingCaption?: string;

  /**
   * Whether multi-select mode is active.
   * When true, views show selection checkboxes.
   */
  selectionMode?: boolean;

  /**
   * Set of currently selected tile IDs
   */
  selectedIds?: ReadonlySet<string>;

  /**
   * Handler to toggle selection of a single item
   */
  onToggleItem?: (
    id: string,
    options?: { shiftKey?: boolean; orderedIds?: ReadonlyArray<string> },
  ) => void;

  /**
   * Move / clipboard support.
   * When set, tiles become draggable and folder tiles accept drops.
   * Items in `cutItemIds` are rendered semi-transparent.
   */
  moveSupport?: {
    cutItemIds?: ReadonlySet<string>;
    /** Current folder id; used to skip drops that would land on the source. */
    currentParentId: string | null;
    onMove: (
      items: ReadonlyArray<MoveClipboardItem>,
      targetParentId: string,
    ) => void;
  };
}
