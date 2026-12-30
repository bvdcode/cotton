import { Box, Fade, Portal, useMediaQuery } from "@mui/material";
import { keyframes } from "@mui/material/styles";
import { HOLD_DELAY_MS } from "../hooks/useLongPress";
import type { PressOrigin } from "../types/share";

const TAP_DELAY_MS = 120;
const BUBBLE_PERIOD_MS = 700;

const bubbles = [
  { angle: -80, distance: 0.95, size: 0.22, delay: 0 },
  { angle: 35, distance: 1.05, size: 0.16, delay: 90 },
  { angle: 150, distance: 0.9, size: 0.2, delay: 190 },
  { angle: -20, distance: 1.1, size: 0.13, delay: 280 },
  { angle: -140, distance: 1.05, size: 0.18, delay: 370 },
  { angle: 95, distance: 0.95, size: 0.15, delay: 460 },
] as const;

const swell = keyframes`
  from { transform: scale(0.7); opacity: 0; }
  to { transform: scale(1.35); opacity: 0.2; }
`;

const wobble = keyframes`
  0%, 100% { border-radius: 50% 50% 50% 50% / 50% 50% 50% 50%; }
  25% { border-radius: 58% 42% 47% 53% / 45% 55% 45% 55%; }
  50% { border-radius: 45% 55% 56% 44% / 56% 44% 55% 45%; }
  75% { border-radius: 53% 47% 42% 58% / 48% 56% 44% 52%; }
`;

const rise = keyframes`
  0% { transform: rotate(var(--bubble-angle)) translateX(35%) scale(0); opacity: 0; }
  35% { opacity: 0.75; }
  80% { opacity: 0.5; }
  100% { transform: rotate(var(--bubble-angle)) translateX(var(--bubble-distance)) scale(1); opacity: 0; }
`;

interface HoldBubblesProps {
  origin: PressOrigin | null;
  active: boolean;
  ready: boolean;
}

export const HoldBubbles = ({ origin, active, ready }: HoldBubblesProps) => {
  const reducedMotion = useMediaQuery("(prefers-reduced-motion: reduce)");
  if (!origin || reducedMotion) {
    return null;
  }

  const { x, y, size } = origin;
  return (
    <Portal>
      <Fade in={active} timeout={{ enter: 0, exit: 200 }} unmountOnExit>
        <Box
          aria-hidden
          data-testid="hold-bubbles"
          sx={{
            position: "fixed",
            left: x - size / 2,
            top: y - size / 2,
            width: size,
            height: size,
            zIndex: "tooltip",
            pointerEvents: "none",
          }}
        >
          <Box
            sx={(theme) => ({
              position: "absolute",
              inset: 0,
              scale: ready ? "1.15" : "1",
              transition: theme.transitions.create("scale", {
                duration: theme.transitions.duration.shorter,
              }),
            })}
          >
            <Box
              sx={{
                position: "absolute",
                inset: 0,
                bgcolor: "primary.main",
                animation: `${swell} ${HOLD_DELAY_MS - TAP_DELAY_MS}ms ease-out ${TAP_DELAY_MS}ms both, ${wobble} ${BUBBLE_PERIOD_MS}ms ease-in-out infinite`,
              }}
            />
          </Box>
          {bubbles.map((bubble) => (
            <Box
              key={bubble.angle}
              sx={{
                "--bubble-angle": `${bubble.angle}deg`,
                "--bubble-distance": `${bubble.distance * size}px`,
                position: "absolute",
                left: `${50 - bubble.size * 50}%`,
                top: `${50 - bubble.size * 50}%`,
                width: `${bubble.size * 100}%`,
                height: `${bubble.size * 100}%`,
                borderRadius: "50%",
                bgcolor: "primary.main",
                animation: `${rise} ${BUBBLE_PERIOD_MS}ms ease-out ${TAP_DELAY_MS + bubble.delay}ms infinite backwards`,
              }}
            />
          ))}
        </Box>
      </Fade>
    </Portal>
  );
};
