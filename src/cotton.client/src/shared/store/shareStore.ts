import { create } from "zustand";
import type { PressOrigin, ShareLinkTarget } from "../types/share";

export interface ShareView {
  step: "mode" | "dialog";
  target: ShareLinkTarget;
  origin?: PressOrigin;
}

interface ShareState {
  view: ShareView | null;
  show: (view: ShareView) => void;
  close: () => void;
}

export const useShareStore = create<ShareState>()((set) => ({
  view: null,
  show: (view) => set({ view }),
  close: () => set({ view: null }),
}));
