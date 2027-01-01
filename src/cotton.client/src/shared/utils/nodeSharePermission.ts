import type { NodeSharePermission } from "../api/layoutsApi";

export const getNodeSharePermissionKey = (
  permission: NodeSharePermission,
): string => {
  switch (permission) {
    case "Viewer":
      return "files:share.people.viewer";
    case "Editor":
      return "files:share.people.editor";
  }
};
