export interface ShareLinkTarget {
  kind: "file" | "folder";
  id: string;
  name: string;
  encrypted?: boolean;
}

export interface PressOrigin {
  x: number;
  y: number;
  size: number;
}

export type ShareHandler = (
  target: ShareLinkTarget,
  origin?: PressOrigin,
) => void;
