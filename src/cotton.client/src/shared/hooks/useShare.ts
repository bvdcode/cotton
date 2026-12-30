import { useCallback } from "react";
import { useTranslation } from "react-i18next";
import { useShareStore } from "../store/shareStore";
import {
  selectShareClickMode,
  useUserPreferencesStore,
} from "../store/userPreferencesStore";
import type { ShareHandler } from "../types/share";
import { shareQuickly } from "../utils/shareQuickly";

export const useShare = (): {
  share: ShareHandler;
  openShareDialog: ShareHandler;
} => {
  const { t } = useTranslation("files");
  const show = useShareStore((state) => state.show);

  const openShareDialog = useCallback<ShareHandler>(
    (target, origin) => show({ step: "dialog", target, origin }),
    [show],
  );

  const share = useCallback<ShareHandler>(
    (target, origin) => {
      const mode = selectShareClickMode(useUserPreferencesStore.getState());
      switch (mode) {
        case "quick":
          void shareQuickly(target, t);
          return;
        case "dialog":
          openShareDialog(target, origin);
          return;
        case null:
          show({ step: "mode", target, origin });
      }
    },
    [openShareDialog, show, t],
  );

  return { share, openShareDialog };
};
