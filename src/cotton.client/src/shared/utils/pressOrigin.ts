import type { PressOrigin } from "../types/share";

export const getPressOrigin = (element: Element): PressOrigin => {
  const { left, top, width, height } = element.getBoundingClientRect();
  return {
    x: left + width / 2,
    y: top + height / 2,
    size: Math.min(width, height),
  };
};
