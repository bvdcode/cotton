import {
  act,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import type { HlsConfig } from "hls.js";
import { describe, expect, it, vi } from "vitest";
import { HlsVideoLightboxSlide } from "./MediaLightboxSlideComponents";
import {
  HLS_VIDEO_SLIDE_TYPE,
  type SlideHlsVideo,
  type SlideWithTitle,
} from "@shared/types/mediaLightbox";

vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));

const slide: SlideHlsVideo & SlideWithTitle = {
  type: HLS_VIDEO_SLIDE_TYPE,
  src: "/video/master.m3u8",
  fileId: "video",
  fileName: "video.mkv",
};

describe("HlsVideoLightboxSlide", () => {
  it("reports native HLS errors only while the video is active", async () => {
    vi.stubGlobal("Hls", { isSupported: () => false });
    vi.spyOn(HTMLMediaElement.prototype, "canPlayType").mockReturnValue(
      "maybe",
    );
    vi.spyOn(HTMLMediaElement.prototype, "load").mockImplementation(() => {});
    const props = {
      currentItemId: slide.fileId,
      offset: 0,
      setActiveVideoElementForFile: vi.fn(),
      slide,
    };
    try {
      const { container, rerender } = render(
        <HlsVideoLightboxSlide {...props} />,
      );
      const video = container.querySelector("video")!;
      await waitFor(() => expect(video).toHaveAttribute("src", slide.src));
      fireEvent.error(video);
      expect(screen.getByRole("alert")).toHaveTextContent(
        "preview.video.playbackError",
      );

      rerender(<HlsVideoLightboxSlide {...props} offset={1} />);
      expect(video).not.toHaveAttribute("src");
      fireEvent.error(video);
      expect(screen.queryByRole("alert")).toBeNull();
    } finally {
      vi.restoreAllMocks();
      vi.unstubAllGlobals();
    }
  });

  it("keeps the active video registered across lightbox renders", () => {
    const setActiveVideoElementForFile = vi.fn();
    const props = {
      currentItemId: slide.fileId,
      offset: 0,
      setActiveVideoElementForFile,
      slide,
    };
    const { container, rerender, unmount } = render(
      <HlsVideoLightboxSlide {...props} />,
    );
    const element = container.querySelector("video");
    expect(element).not.toBeNull();
    expect(setActiveVideoElementForFile).toHaveBeenCalledExactlyOnceWith(
      slide.fileId,
      element,
    );

    rerender(<HlsVideoLightboxSlide {...props} slide={{ ...slide }} />);
    expect(setActiveVideoElementForFile).toHaveBeenCalledTimes(1);

    unmount();
    expect(setActiveVideoElementForFile).toHaveBeenCalledTimes(2);
    expect(setActiveVideoElementForFile).toHaveBeenLastCalledWith(
      slide.fileId,
      null,
    );
  });

  it("allows the full segment timeout for HLS planning and reports fatal errors", async () => {
    type LoadPolicies = Pick<
      HlsConfig,
      "manifestLoadPolicy" | "playlistLoadPolicy" | "fragLoadPolicy"
    >;
    const configure = vi.fn<(config: LoadPolicies) => void>();
    const on =
      vi.fn<
        (
          event: string,
          handler: (
            event: string,
            data: { fatal: boolean; response?: { code: number } },
          ) => void,
        ) => void
      >();
    class Hls {
      static isSupported = () => true;
      static DefaultConfig = {
        manifestLoadPolicy: {
          default: {
            maxTimeToFirstByteMs: Infinity,
            maxLoadTimeMs: 20_000,
            timeoutRetry: { maxNumRetry: 2 },
          },
        },
        playlistLoadPolicy: {
          default: {
            maxTimeToFirstByteMs: 10_000,
            maxLoadTimeMs: 20_000,
            errorRetry: { maxNumRetry: 3 },
          },
        },
        fragLoadPolicy: {
          default: {
            maxTimeToFirstByteMs: 10_000,
            maxLoadTimeMs: 120_000,
          },
        },
      };
      static Events = {
        MEDIA_ATTACHED: "hlsMediaAttached",
        MANIFEST_PARSED: "hlsManifestParsed",
        ERROR: "hlsError",
      };

      constructor(config: LoadPolicies) {
        configure(config);
      }

      on = on;
      attachMedia = vi.fn();
      destroy = vi.fn();
    }
    vi.stubGlobal("Hls", Hls);

    try {
      render(
        <HlsVideoLightboxSlide
          slide={slide}
          offset={0}
          currentItemId={slide.fileId}
          setActiveVideoElementForFile={vi.fn()}
        />,
      );
      await waitFor(() =>
        expect(on).toHaveBeenCalledWith("hlsError", expect.any(Function)),
      );
      const config = configure.mock.calls[0]?.[0];
      const expected = {
        maxTimeToFirstByteMs: 120_000,
        maxLoadTimeMs: 120_000,
      };
      expect(config?.fragLoadPolicy.default).toEqual(expected);
      expect(config?.manifestLoadPolicy.default).toEqual({
        ...expected,
        timeoutRetry: { maxNumRetry: 2 },
      });
      expect(config?.playlistLoadPolicy.default).toEqual({
        ...expected,
        errorRetry: { maxNumRetry: 3 },
      });
      expect(Hls.DefaultConfig.manifestLoadPolicy.default.maxLoadTimeMs).toBe(
        20_000,
      );
      const onError = on.mock.calls.find(
        ([event]) => event === "hlsError",
      )?.[1];

      act(() => onError?.("hlsError", { fatal: false }));
      expect(screen.queryByRole("alert")).toBeNull();
      const badge = screen.getByText("HLS");
      fireEvent.mouseOver(badge);
      expect((await screen.findByRole("tooltip")).textContent).toBe(
        "preview.video.hlsHelp",
      );

      act(() => onError?.("hlsError", { fatal: true }));
      expect(screen.getByRole("alert")).toHaveTextContent(
        "preview.video.playbackError",
      );
      act(() =>
        onError?.("hlsError", { fatal: true, response: { code: 400 } }),
      );
      expect(screen.getByRole("alert")).toHaveTextContent(
        "preview.video.transcodeError",
      );
      expect(screen.queryByRole("status")).toBeNull();
    } finally {
      vi.unstubAllGlobals();
    }
  });
});
