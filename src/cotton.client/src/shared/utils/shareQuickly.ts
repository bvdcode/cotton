import type { TFunction } from "i18next";
import { toast } from "@shared/ui/notifications";
import type { ShareLinkTarget } from "../types/share";
import { getDefaultShareLinkSettings } from "./createShareLink";
import { obtainShareLink } from "./obtainShareLink";
import { copyShareLink, openSystemShare } from "./shareLinkAction";
import { showShareLinkExpirationNotice } from "./shareLinkExpirationNotice";

const getMessageKeys = (kind: ShareLinkTarget["kind"]) => {
  switch (kind) {
    case "file":
      return {
        message: "files:share.message",
        copied: "files:share.copied",
      };
    case "folder":
      return {
        message: "files:share.folderMessage",
        copied: "files:share.folderCopied",
      };
  }
};

export const buildShareMessage = (
  target: ShareLinkTarget,
  t: TFunction,
): string => t(getMessageKeys(target.kind).message, { name: target.name });

export const shareQuickly = async (
  target: ShareLinkTarget,
  t: TFunction,
): Promise<void> => {
  const settings = getDefaultShareLinkSettings();
  const toastId = `share-${target.kind}-${target.id}`;
  let url: string;
  try {
    ({ url } = await obtainShareLink(target, settings));
  } catch {
    toast.error(t("files:share.errors.link"), { toastId });
    return;
  }

  const copied = await copyShareLink(url);
  if (copied) {
    toast.success(
      t(getMessageKeys(target.kind).copied, { name: target.name }),
      { toastId },
    );
  }
  const outcome = await openSystemShare({
    title: target.name,
    text: buildShareMessage(target, t),
    url,
  });
  if (copied || outcome === "shared") {
    showShareLinkExpirationNotice(settings.minutes, t);
  } else if (outcome === "unavailable") {
    toast.error(t("files:share.errors.copy"), { toastId });
  }
};
