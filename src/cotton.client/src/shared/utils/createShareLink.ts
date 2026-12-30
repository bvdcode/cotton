import { filesApi } from "../api/filesApi";
import { layoutsApi } from "../api/layoutsApi";
import type { ShareLinkTarget } from "../types/share";
import { shareLinks } from "./shareLinks";

export interface ShareLinkSettings {
  minutes: number | null;
  name: string;
  allowUpload: boolean;
  hideFolderContent: boolean;
}

const requestShareLink = (
  target: ShareLinkTarget,
  { minutes, name, allowUpload, hideFolderContent }: ShareLinkSettings,
): Promise<string> => {
  switch (target.kind) {
    case "file":
      return filesApi.getShareLink(target.id, minutes, name);
    case "folder":
      return layoutsApi.getNodeShareLink(
        target.id,
        minutes,
        name,
        allowUpload,
        hideFolderContent,
      );
  }
};

export const createShareLink = async (
  target: ShareLinkTarget,
  settings: ShareLinkSettings,
): Promise<string> => {
  const response = await requestShareLink(target, settings);
  const token = shareLinks.tryExtractTokenFromDownloadUrl(response);
  if (!token) {
    throw new Error("Share link response has no token.");
  }
  return shareLinks.buildShareUrl(token);
};
