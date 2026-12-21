import * as React from "react";
import { Chip, Tooltip } from "@mui/material";
import { useTranslation } from "react-i18next";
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
}

type PlaybackFailure = {
  src: string;
  message: "preview.video.playbackError" | "preview.video.transcodeError";
};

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
}) => {
  const { t } = useTranslation("files");
  const videoRef = React.useRef<HTMLVideoElement | null>(null);
  const [failure, setFailure] = React.useState<PlaybackFailure | null>(null);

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
      setFailure({ src, message: "preview.video.playbackError" });
    };

    void (async () => {
      const Hls = await loadHls().catch(() => null);
      if (cancelled) {
        return;
      }

      setFailure(null);
      if (!Hls?.isSupported()) {
        if (videoElement.canPlayType(HLS_PLAYLIST_MIME_TYPE)) {
          videoElement.addEventListener("error", showPlaybackError);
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
        if (cancelled || !error.fatal) {
          return;
        }
        if (error.response?.code === 400) {
          setFailure({ src, message: "preview.video.transcodeError" });
          return;
        }
        showPlaybackError();
      });
      hls.attachMedia(videoElement);
    })();

    const mountedVideo = videoElement;
    return () => {
      cancelled = true;
      mountedVideo.removeEventListener("error", showPlaybackError);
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
          title={t("preview.video.hlsHelp")}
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
      {active && failure?.src === src && (
        <div className="media-lightbox__hls-error" role="alert">
          {t(failure.message)}
        </div>
      )}
    </div>
  );
};
