import { useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { useTranslation } from "react-i18next";
import { isAxiosError } from "@shared/api/httpClient";
import { queryKeys } from "@shared/api/queries/queryKeys";
import type { ShareLinkTarget } from "@shared/types/share";
import {
  createShareLink,
  getDefaultShareLinkSettings,
} from "@shared/utils/createShareLink";
import {
  obtainShareLink,
  type ObtainedShareLink,
} from "@shared/utils/obtainShareLink";
import {
  canOpenSystemShare,
  copyShareLink,
  openSystemShare,
} from "@shared/utils/shareLinkAction";
import { shareLinks } from "@shared/utils/shareLinks";
import { buildShareMessage } from "@shared/utils/shareQuickly";
import {
  getShareLinkDuration,
  getShareLinkExpirationMinutes,
  isValidShareLinkName,
  type ShareLinkDurationUnit,
} from "@shared/utils/shareLinkOptions";
import { useCopyFeedback } from "./useCopyFeedback";

export const useShareLinkForm = (target: ShareLinkTarget) => {
  const { t } = useTranslation(["files", "common"]);
  const [initial] = useState(getDefaultShareLinkSettings);
  const [applied, setApplied] = useState(initial);
  const [replacedToken, setReplacedToken] = useState<string>();
  const [initialDuration] = useState(() =>
    getShareLinkDuration(applied.minutes),
  );
  const [allowUpload, setAllowUpload] = useState(applied.allowUpload);
  const [hideFolderContent, setHideFolderContent] = useState(
    applied.hideFolderContent,
  );
  const [name, setName] = useState(applied.name);
  const [duration, setDuration] = useState(initialDuration.value);
  const [unit, setUnit] = useState<ShareLinkDurationUnit>(initialDuration.unit);
  const [copyFailed, setCopyFailed] = useState(false);
  const [copied, markCopied] = useCopyFeedback();
  const request = useQuery({
    queryKey: queryKeys.shareLink(target, applied, replacedToken),
    queryFn: async (): Promise<ObtainedShareLink> =>
      applied === initial
        ? obtainShareLink(target, applied)
        : {
            url: await createShareLink(target, applied, replacedToken),
            existing: false,
          },
    staleTime: Infinity,
    gcTime: 0,
    retry: false,
    refetchOnReconnect: false,
    refetchOnWindowFocus: false,
  });

  const minutes = getShareLinkExpirationMinutes(duration, unit);
  const validName = isValidShareLinkName(name);
  const changed =
    minutes !== applied.minutes ||
    name.trim() !== applied.name ||
    allowUpload !== applied.allowUpload ||
    hideFolderContent !== applied.hideFolderContent;
  const pending = request.isFetching;
  const link = changed ? "" : (request.data?.url ?? "");

  const createLink = () => {
    if (minutes === undefined || !validName || pending) {
      return;
    }
    setCopyFailed(false);
    if (changed) {
      if (request.data && !request.data.existing) {
        setReplacedToken(
          shareLinks.tryExtractTokenFromDownloadUrl(request.data.url) ??
            undefined,
        );
      }
      setApplied({
        minutes,
        name: name.trim(),
        allowUpload,
        hideFolderContent,
      });
    } else if (request.isError) {
      void request.refetch();
    }
  };

  const copyLink = async () => {
    const success = await copyShareLink(link);
    setCopyFailed(!success);
    if (success) {
      markCopied();
    }
  };

  const sendLink = async () => {
    const outcome = await openSystemShare({
      title: target.name,
      text: buildShareMessage(target, t),
      url: link,
    });
    if (outcome === "unavailable") {
      await copyLink();
    }
  };

  const getError = (): string => {
    if (copyFailed) {
      return t("share.errors.copy");
    }
    if (changed || !request.isError) {
      return "";
    }
    return isAxiosError(request.error) && request.error.response?.status === 409
      ? t("share.options.nameTaken")
      : t("share.errors.link");
  };

  return {
    allowUpload,
    setAllowUpload,
    hideFolderContent,
    setHideFolderContent,
    name,
    setName,
    duration,
    setDuration,
    unit,
    setUnit,
    pending,
    needsCreation: changed || request.isError,
    link,
    error: getError(),
    copied,
    copyLabel: copied ? t("common:actions.copied") : t("common:actions.copy"),
    canSend: canOpenSystemShare(),
    minutes,
    validName,
    createLink,
    copyLink,
    sendLink,
  };
};
