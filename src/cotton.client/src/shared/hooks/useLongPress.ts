import { useCallback, useEffect, useRef, useState } from "react";
import type { MouseEvent, PointerEvent } from "react";
import type { PressOrigin } from "../types/share";
import { getPressOrigin } from "../utils/pressOrigin";

export const HOLD_DELAY_MS = 500;
const MOVE_TOLERANCE_PX = 8;

export const useLongPress = (
  onLongPress: (origin: PressOrigin) => void,
  disabled = false,
) => {
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const start = useRef<{ id: number; x: number; y: number } | null>(null);
  const held = useRef(false);
  const [ready, setReady] = useState(false);
  const [pressing, setPressing] = useState(false);
  const [origin, setOrigin] = useState<PressOrigin | null>(null);

  const clear = useCallback(() => {
    if (timer.current !== null) {
      clearTimeout(timer.current);
      timer.current = null;
    }
    start.current = null;
  }, []);

  const cancel = useCallback(() => {
    clear();
    setReady(false);
    setPressing(false);
  }, [clear]);

  if (disabled && (ready || pressing)) {
    setReady(false);
    setPressing(false);
  }

  useEffect(() => {
    if (disabled) {
      clear();
    }
    return clear;
  }, [clear, disabled]);

  const handlers = {
    onPointerDown: (event: PointerEvent<HTMLElement>) => {
      cancel();
      held.current = false;
      if (disabled || event.button !== 0 || !event.isPrimary) {
        return;
      }
      start.current = {
        id: event.pointerId,
        x: event.clientX,
        y: event.clientY,
      };
      setOrigin(getPressOrigin(event.currentTarget));
      setPressing(true);
      timer.current = setTimeout(() => {
        held.current = true;
        timer.current = null;
        setReady(true);
      }, HOLD_DELAY_MS);
    },
    onPointerMove: (event: PointerEvent<HTMLElement>) => {
      const origin = start.current;
      if (
        origin &&
        origin.id === event.pointerId &&
        (Math.abs(event.clientX - origin.x) > MOVE_TOLERANCE_PX ||
          Math.abs(event.clientY - origin.y) > MOVE_TOLERANCE_PX)
      ) {
        cancel();
      }
    },
    onPointerUp: (event: PointerEvent<HTMLElement>) => {
      const activate =
        !disabled && held.current && start.current?.id === event.pointerId;
      cancel();
      if (activate) {
        onLongPress(getPressOrigin(event.currentTarget));
      }
    },
    onPointerCancel: cancel,
    onPointerLeave: cancel,
    onClickCapture: (event: MouseEvent<HTMLElement>) => {
      if (held.current && event.detail !== 0) {
        held.current = false;
        event.preventDefault();
        event.stopPropagation();
      }
    },
    onContextMenu: (event: MouseEvent<HTMLElement>) => {
      event.preventDefault();
    },
  };
  return { handlers, ready, pressing, origin };
};
