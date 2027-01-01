import { Folder, FolderShared } from "@mui/icons-material";
import type { SxProps, Theme } from "@mui/material";
import type { IconResult } from "./types";

/**
 * Icon size constant - shared across all file system icons
 */
export const ICON_SIZE = 120;

const folderIconSx: SxProps<Theme> = {
  fontSize: ICON_SIZE,
  color: (theme) =>
    theme.palette.mode === "light" ? "rgba(0, 0, 0, 0.26)" : "inherit",
};

/**
 * Get folder icon with theme-aware styling
 *
 * Single Responsibility: Only handles folder icon rendering
 * Consistent sizing and theming for all folders
 */
export function getFolderIcon(): IconResult {
  return <Folder sx={folderIconSx} />;
}

export function getMountedFolderIcon(title: string): IconResult {
  return <FolderShared titleAccess={title} sx={folderIconSx} />;
}
