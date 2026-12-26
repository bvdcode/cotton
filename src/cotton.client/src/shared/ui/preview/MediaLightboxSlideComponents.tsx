import React from "react";
import { Box, Tooltip } from "@mui/material";
import { Stream } from "@mui/icons-material";
import { useTranslation } from "react-i18next";
import type { Slide } from "yet-another-react-lightbox";
import type { SlideWithTitle } from "@shared/types/mediaLightbox";
import {
  HLS_VIDEO_SLIDE_TYPE,
  isSlideWithTitle,
} from "@shared/types/mediaLightbox";
import { HlsVideoSlide } from "./HlsVideoSlide";
import { darkTheme } from "../../theme";
import { formatBytes } from "../../utils/formatBytes";

type SetActiveVideoElementForFile = (
  fileId: string,
  element: HTMLVideoElement | null,
) => void;
const LIGHTBOX_TITLE_SEPARATOR = "\u2022";

type HlsVideoLightboxSlideProps = {
  currentItemId: string | null;
  offset: number;
  setActiveVideoElementForFile: SetActiveVideoElementForFile;
  slide: Slide;
};

export const HlsVideoLightboxSlide = ({
  currentItemId,
  offset,
  setActiveVideoElementForFile,
  slide,
}: HlsVideoLightboxSlideProps) => {
  const fileId = isSlideWithTitle(slide) ? slide.fileId : null;
  const handleVideoElementChange = React.useCallback(
    (element: HTMLVideoElement | null) => {
      if (fileId !== null) {
        setActiveVideoElementForFile(fileId, element);
      }
    },
    [fileId, setActiveVideoElementForFile],
  );

  if (slide.type !== HLS_VIDEO_SLIDE_TYPE || fileId === null) {
    return undefined;
  }

  return (
    <HlsVideoSlide
      src={slide.src}
      poster={slide.poster}
      width={slide.width}
      height={slide.height}
      active={offset === 0 && fileId === currentItemId}
      onVideoElementChange={handleVideoElementChange}
    />
  );
};

export const MediaLightboxSlideHeader = ({ slide }: { slide: Slide }) => {
  const { t } = useTranslation("files");
  const source = isSlideWithTitle(slide) ? slide : undefined;
  const maybeTitle = isSlideWithTitle(slide) ? slide.title : undefined;
  const title = typeof maybeTitle === "string" ? maybeTitle : "";
  const parts = title
    .split(LIGHTBOX_TITLE_SEPARATOR)
    .map((p: string) => p.trim())
    .filter((p: string) => p.length > 0);

  const counter = parts[0] ?? "";
  const size =
    source?.sizeBytes !== undefined ? formatBytes(source.sizeBytes) : "";
  const name = source?.fileName ?? "";
  const isHls = slide.type === HLS_VIDEO_SLIDE_TYPE;
  const hlsHelp = t("preview.video.hlsHelp");

  return (
    <Box
      className="media-lightbox__header"
      aria-label={title}
      sx={{ color: darkTheme.palette.text.primary }}
    >
      <span className="media-lightbox__counter">{counter}</span>
      <span className="media-lightbox__meta">
        {size ? (
          <>
            <span className="media-lightbox__sep">
              {LIGHTBOX_TITLE_SEPARATOR}
            </span>
            <span className="media-lightbox__size">{size}</span>
          </>
        ) : null}
        {name ? (
          <>
            <span className="media-lightbox__sep">
              {LIGHTBOX_TITLE_SEPARATOR}
            </span>
            <span className="media-lightbox__name">{name}</span>
          </>
        ) : null}
        {isHls ? (
          <Tooltip
            title={hlsHelp}
            placement="bottom-start"
            describeChild
            slotProps={{ popper: { disablePortal: true } }}
          >
            <Box
              component="span"
              className="media-lightbox__hls-indicator"
              aria-label={hlsHelp}
              sx={{
                color: "success.main",
                display: "inline-flex",
                alignItems: "center",
                pointerEvents: "auto",
              }}
            >
              <Stream fontSize="small" />
            </Box>
          </Tooltip>
        ) : null}
      </span>
    </Box>
  );
};

type MediaLightboxSlideContainerProps = {
  children?: React.ReactNode;
  currentItemId: string | null;
  handleSlideImageError: (slide: Slide) => void;
  setActiveVideoElementForFile: SetActiveVideoElementForFile;
  slide: Slide;
};

export const MediaLightboxSlideContainer = ({
  children,
  currentItemId,
  handleSlideImageError,
  setActiveVideoElementForFile,
  slide,
}: MediaLightboxSlideContainerProps) => {
  const lightboxSlide = slide as Partial<SlideWithTitle>;
  const fileId =
    typeof lightboxSlide.fileId === "string" ? lightboxSlide.fileId : null;
  const previewUrl =
    slide.type === "image"
      ? (slide as { thumbnail?: string }).thumbnail
      : undefined;

  return (
    <div
      className="media-lightbox__tap-area"
      data-cotton-media-lightbox-file-id={fileId ?? undefined}
      onPlayCapture={(event) => {
        const target = event.target;
        if (
          fileId &&
          fileId === currentItemId &&
          target instanceof HTMLVideoElement
        ) {
          setActiveVideoElementForFile(fileId, target);
        }
      }}
      onErrorCapture={() => {
        void handleSlideImageError(slide);
      }}
    >
      {previewUrl && (
        <img
          src={previewUrl}
          alt=""
          aria-hidden
          draggable={false}
          className="media-lightbox__preview-bg"
        />
      )}
      {children}
    </div>
  );
};
