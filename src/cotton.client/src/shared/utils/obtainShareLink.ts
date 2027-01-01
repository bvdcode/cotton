import { queryClient } from "../api/queries/queryClient";
import {
  sharedLinksQueryOptions,
  type SharedLinksSnapshot,
} from "../api/queries/sharedLinks";
import type { SharedLink } from "../api/sharedLinksApi";
import { useAuthStore } from "../store/authStore";
import type { ShareLinkTarget } from "../types/share";
import { createShareLink, type ShareLinkSettings } from "./createShareLink";
import { shareLinks } from "./shareLinks";

const minuteMs = 60_000;
const minimumRemainingShare = 0.9;

export interface ObtainedShareLink {
  url: string;
  existing: boolean;
}

const hasRequestedLifetime = (
  expiresAt: string | null,
  minutes: number | null,
  serverTime: number,
): boolean => {
  if (expiresAt === null || minutes === null) {
    return expiresAt === minutes;
  }
  const requested = minutes * minuteMs;
  const remaining = Date.parse(expiresAt) - serverTime;
  return (
    remaining <= requested && remaining >= requested * minimumRemainingShare
  );
};

export const findReusableShareLink = (
  { links, serverTime }: SharedLinksSnapshot,
  target: ShareLinkTarget,
  settings: ShareLinkSettings,
): SharedLink | undefined =>
  links.find(
    (link) =>
      link.targetId === target.id &&
      link.sharedName === link.name &&
      !link.deleteAfterUse &&
      link.allowUpload === settings.allowUpload &&
      link.hideFolderContent === settings.hideFolderContent &&
      hasRequestedLifetime(link.expiresAt, settings.minutes, serverTime),
  );

export const obtainShareLink = async (
  target: ShareLinkTarget,
  settings: ShareLinkSettings,
): Promise<ObtainedShareLink> => {
  const snapshot = await queryClient.fetchQuery({
    ...sharedLinksQueryOptions(useAuthStore.getState().user?.id ?? "", false),
    staleTime: 0,
  });
  const link = findReusableShareLink(snapshot, target, settings);
  return link
    ? { url: shareLinks.buildShareUrl(link.token), existing: true }
    : { url: await createShareLink(target, settings), existing: false };
};
