import * as React from "react";
import { Chip, Tooltip } from "@mui/material";
import type HlsInstance from "hls.js";
import type { LoadPolicy } from "hls.js";
import hlsScriptUrl from "hls.js/dist/hls.min.js?url";
import { darkTheme } from "../../theme";

const HLS_PLAYLIST_MIME_TYPE = "application/vnd.apple.mpegurl";

type HlsConstructor = typeof HlsInstance;

declare global {
  interface Window {
    Hls?: HlsConstructor;
  }
}

interface HlsVideoSlideProps {
  src: string;
  poster?: string;
  width?: number;
  height?: number;
  active: boolean;
  onVideoElementChange?: (element: HTMLVideoElement | null) => void;
  helpText: string;
  errorText: string;
}

let hlsLoadPromise: Promise<HlsConstructor> | null = null;

function withPreparationTime(
  policy: LoadPolicy,
  segmentTimeout: number,
): LoadPolicy {
  const timeout = Math.max(policy.default.maxLoadTimeMs, segmentTimeout);
  return {
    ...policy,
    default: {
      ...policy.default,
      maxTimeToFirstByteMs: timeout,
      maxLoadTimeMs: timeout,
    },
  };
}

function loadHls(): Promise<HlsConstructor> {
  if (window.Hls) {
    return Promise.resolve(window.Hls);
  }

  hlsLoadPromise ??= new Promise((resolve, reject) => {
    const existingScript = document.querySelector<HTMLScriptElement>(
      "script[data-cotton-hls]",
    );
    const handleLoad = () => {
      if (window.Hls) {
        resolve(window.Hls);
        return;
      }

      hlsLoadPromise = null;
      reject(new Error("hls.js loaded without exposing window.Hls"));
    };
    const handleError = () => {
      hlsLoadPromise = null;
      reject(new Error("Failed to load hls.js"));
    };

    if (existingScript) {
      existingScript.addEventListener("load", handleLoad, { once: true });
      existingScript.addEventListener("error", handleError, { once: true });
      return;
    }

    const script = document.createElement("script");
    script.src = hlsScriptUrl;
    script.async = true;
    script.dataset.cottonHls = "true";
    script.addEventListener("load", handleLoad, { once: true });
    script.addEventListener("error", handleError, { once: true });
    document.head.appendChild(script);
  });

  return hlsLoadPromise;
}

export const HlsVideoSlide: React.FC<HlsVideoSlideProps> = ({
  src,
  poster,
  width,
  height,
  active,
  onVideoElementChange,
  helpText,
  errorText,
}) => {
  const videoRef = React.useRef<HTMLVideoElement | null>(null);
  const [failedSource, setFailedSource] = React.useState<string | null>(null);
  const loadFailed = active && failedSource === src;

  React.useEffect(() => {
    onVideoElementChange?.(active ? videoRef.current : null);
    return () => {
      onVideoElementChange?.(null);
    };
  }, [active, onVideoElementChange]);

  React.useEffect(() => {
    if (!active) {
      return;
    }

    const videoElement = videoRef.current;
    if (!videoElement) {
      return;
    }

    let cancelled = false;
    let hlsInstance: HlsInstance | null = null;
    const showPlaybackError = () => {
      if (!cancelled) {
        setFailedSource(src);
      }
    };

    void (async () => {
      let Hls: HlsConstructor;
      try {
        Hls = await loadHls();
      } catch {
        if (!cancelled && videoElement.canPlayType(HLS_PLAYLIST_MIME_TYPE)) {
          setFailedSource(null);
          videoElement.src = src;
          return;
        }

        showPlaybackError();
        return;
      }

      if (cancelled || !videoRef.current) {
        return;
      }

      setFailedSource(null);
      if (!Hls.isSupported()) {
        if (videoElement.canPlayType(HLS_PLAYLIST_MIME_TYPE)) {
          videoElement.src = src;
          return;
        }
        showPlaybackError();
        return;
      }

      const { manifestLoadPolicy, playlistLoadPolicy, fragLoadPolicy } =
        Hls.DefaultConfig;
      const timeout = fragLoadPolicy.default.maxLoadTimeMs;
      const hls = new Hls({
        autoStartLoad: false,
        manifestLoadPolicy: withPreparationTime(manifestLoadPolicy, timeout),
        playlistLoadPolicy: withPreparationTime(playlistLoadPolicy, timeout),
        fragLoadPolicy: withPreparationTime(fragLoadPolicy, timeout),
      });
      hlsInstance = hls;

      hls.on(Hls.Events.MEDIA_ATTACHED, () => {
        hls.loadSource(src);
      });
      hls.on(Hls.Events.MANIFEST_PARSED, () => {
        hls.startLoad(-1);
      });
      hls.on(Hls.Events.ERROR, (_event, error) => {
        if (error.fatal) {
          showPlaybackError();
        }
      });
      hls.attachMedia(videoRef.current);
    })();

    const mountedVideo = videoElement;
    return () => {
      cancelled = true;
      hlsInstance?.destroy();
      if (mountedVideo.src) {
        mountedVideo.removeAttribute("src");
        mountedVideo.load();
      }
    };
  }, [active, src]);

  return (
    <div className="media-lightbox__hls-slide">
      <video
        ref={videoRef}
        poster={poster}
        controls
        playsInline
        autoPlay
        preload="metadata"
        style={{
          maxWidth: "100%",
          maxHeight: "100%",
          width: width ? `${width}px` : undefined,
          height: height ? `${height}px` : undefined,
          objectFit: "contain",
        }}
      />
      {active && (
        <Tooltip
          title={helpText}
          placement="bottom-start"
          describeChild
          slotProps={{ popper: { disablePortal: true } }}
        >
          <Chip
            label="HLS"
            size="small"
            tabIndex={0}
            className="media-lightbox__hls-badge"
            sx={{
              bgcolor: darkTheme.palette.background.paper,
              color: darkTheme.palette.text.primary,
            }}
          />
        </Tooltip>
      )}
      {loadFailed && (
        <div className="media-lightbox__hls-error" role="alert">
          {errorText}
        </div>
      )}
    </div>
  );
};
