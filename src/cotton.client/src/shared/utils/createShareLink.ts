import { filesApi } from "../api/filesApi";
import { layoutsApi } from "../api/layoutsApi";
import { queryClient } from "../api/queries/queryClient";
import { invalidateSharedLinksQueries } from "../api/queries/sharedLinks";
import {
  selectShareLinkExpireAfterMinutes,
  useUserPreferencesStore,
} from "../store/userPreferencesStore";
import type { ShareLinkTarget } from "../types/share";
import { shareLinks } from "./shareLinks";

export interface ShareLinkSettings {
  minutes: number | null;
  name: string;
  allowUpload: boolean;
  hideFolderContent: boolean;
}

export const getDefaultShareLinkSettings = (): ShareLinkSettings => ({
  minutes: selectShareLinkExpireAfterMinutes(
    useUserPreferencesStore.getState(),
  ),
  name: "",
  allowUpload: false,
  hideFolderContent: false,
});

const requestShareLink = (
  target: ShareLinkTarget,
  { minutes, name, allowUpload, hideFolderContent }: ShareLinkSettings,
  replacedToken?: string,
): Promise<string> => {
  switch (target.kind) {
    case "file":
      return filesApi.getShareLink(target.id, minutes, name, replacedToken);
    case "folder":
      return layoutsApi.getNodeShareLink(
        target.id,
        minutes,
        name,
        allowUpload,
        hideFolderContent,
        replacedToken,
      );
  }
};

export const createShareLink = async (
  target: ShareLinkTarget,
  settings: ShareLinkSettings,
  replacedToken?: string,
): Promise<string> => {
  const response = await requestShareLink(target, settings, replacedToken);
  void invalidateSharedLinksQueries(queryClient);
  const token = shareLinks.tryExtractTokenFromDownloadUrl(response);
  if (!token) {
    throw new Error("Share link response has no token.");
  }
  return shareLinks.buildShareUrl(token);
};
