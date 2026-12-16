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

const slide: SlideHlsVideo & SlideWithTitle = {
  type: HLS_VIDEO_SLIDE_TYPE,
  src: "/video/master.m3u8",
  fileId: "video",
  fileName: "video.mkv",
};

describe("HlsVideoLightboxSlide", () => {
  it("keeps the active video registered across lightbox renders", () => {
    const setActiveVideoElementForFile = vi.fn();
    const props = {
      currentItemId: slide.fileId,
      errorText: "Unable to play",
      helpText: "Loading",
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

    rerender(<HlsVideoLightboxSlide {...props} helpText="Video in parts" />);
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
          handler: (event: string, data: { fatal: boolean }) => void,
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
          helpText="Preparing video"
          errorText="Unable to play"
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
        "Preparing video",
      );

      act(() => onError?.("hlsError", { fatal: true }));
      expect(screen.getByRole("alert").textContent).toBe("Unable to play");
      expect(screen.queryByRole("status")).toBeNull();
    } finally {
      vi.unstubAllGlobals();
    }
  });
});
