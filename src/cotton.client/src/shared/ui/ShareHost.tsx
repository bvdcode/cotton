import { ThemeProvider, type Theme } from "@mui/material/styles";
import { useEffect } from "react";
import { useLocation } from "react-router-dom";
import { useShare } from "../hooks/useShare";
import { useShareStore } from "../store/shareStore";
import { useUserPreferencesStore } from "../store/userPreferencesStore";
import type { ShareClickMode } from "../types/shareClickMode";
import { ShareClickModeDialog } from "./ShareClickModeDialog";
import { ShareLinkDialog } from "./ShareLinkDialog";

const FOREGROUND_Z_INDEX = 10000;

const withForegroundLayers = (theme: Theme): Theme => ({
  ...theme,
  zIndex: {
    ...theme.zIndex,
    modal: FOREGROUND_Z_INDEX,
    tooltip: FOREGROUND_Z_INDEX + 1,
  },
});

const ShareViewContent = () => {
  const { pathname } = useLocation();
  const view = useShareStore((state) => state.view);
  const close = useShareStore((state) => state.close);
  const setMode = useUserPreferencesStore((state) => state.setShareClickMode);
  const { share } = useShare();

  useEffect(() => close, [close, pathname]);

  if (!view) {
    return null;
  }

  switch (view.step) {
    case "mode":
      return (
        <ShareClickModeDialog
          onSelect={(mode: ShareClickMode) => {
            close();
            setMode(mode);
            share(view.target, view.origin);
          }}
          onClose={close}
        />
      );
    case "dialog":
      return (
        <ShareLinkDialog
          key={view.target.id}
          target={view.target}
          origin={view.origin}
          onClose={close}
        />
      );
  }
};

export const ShareHost = () => (
  <ThemeProvider theme={withForegroundLayers}>
    <ShareViewContent />
  </ThemeProvider>
);
