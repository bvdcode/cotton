import { describe, expect, it } from "vitest";
import {
  getFileExtension,
  getFileTypeInfo,
  isAudioFile,
  isImageFile,
  isPdfFile,
  isTextFile,
  isVideoFile,
} from "./fileTypes";

describe("getFileExtension", () => {
  it("returns the lowercase final extension segment", () => {
    expect(getFileExtension("Report.PDF")).toBe("pdf");
    expect(getFileExtension("archive.tar.GZ")).toBe("gz");
  });

  it("returns the original lowercase name when there is no dot", () => {
    expect(getFileExtension("README")).toBe("readme");
  });
});

describe("file type predicates", () => {
  it("recognizes image files", () => {
    expect(isImageFile("photo.jpg")).toBe(true);
    expect(isImageFile("photo.PNG")).toBe(true);
    expect(isImageFile("photo.heic")).toBe(true);
    expect(isImageFile("document.pdf")).toBe(false);
  });

  it.each([
    "cr2", "cr3", "nef", "nrw", "arw", "dng", "raf", "orf", "rw2", "pef", "srw",
  ])("treats .%s RAW files as images", (extension) => {
    const fileName = `photo.${extension}`;
    expect(isImageFile(fileName)).toBe(true);
    expect(getFileTypeInfo(fileName).type).toBe("image");
  });

  it("recognizes pdf files", () => {
    expect(isPdfFile("document.pdf")).toBe(true);
    expect(isPdfFile("document.PDF")).toBe(true);
    expect(isPdfFile("image.png")).toBe(false);
  });

  it("recognizes only supported inline video extensions", () => {
    expect(isVideoFile("clip.mp4")).toBe(true);
    expect(isVideoFile("clip.webm")).toBe(true);
    expect(isVideoFile("clip.avi")).toBe(false);
  });

  it("recognizes supported audio extensions", () => {
    expect(isAudioFile("song.mp3")).toBe(true);
    expect(isAudioFile("song.flac")).toBe(true);
    expect(isAudioFile("song.aac")).toBe(false);
  });

  it("recognizes text-like extensions", () => {
    expect(isTextFile("notes.md")).toBe(true);
    expect(isTextFile("data.json")).toBe(true);
    expect(isTextFile("config.yml")).toBe(true);
    expect(isTextFile("Program.cs")).toBe(true);
    expect(isTextFile("lyrics.lrc")).toBe(true);
    expect(isTextFile("captions.srt")).toBe(true);
    expect(isTextFile("Dockerfile")).toBe(true);
    expect(isTextFile("document.docx")).toBe(false);
  });
});

describe("getFileTypeInfo", () => {
  it("treats SVG as an inline image even with XML content type", () => {
    expect(getFileTypeInfo("logo.svg", "text/xml")).toEqual({
      type: "image",
      supportsPreview: true,
      supportsInlineView: true,
    });
  });

  it("downgrades unsupported video containers reported by content type", () => {
    expect(getFileTypeInfo("clip.avi", "video/x-msvideo")).toEqual({
      type: "other",
      supportsPreview: false,
      supportsInlineView: false,
    });
  });

  it("opens server-transcodable video containers inline", () => {
    expect(
      getFileTypeInfo("clip.avi", "video/x-msvideo", {
        requiresVideoTranscoding: true,
      }),
    ).toEqual({
      type: "video",
      supportsPreview: true,
      supportsInlineView: true,
    });
  });

  it("ignores transcoding flag on non-video content", () => {
    expect(
      getFileTypeInfo("notes.txt", "text/plain", {
        requiresVideoTranscoding: true,
      }),
    ).toEqual({
      type: "text",
      supportsPreview: true,
      supportsInlineView: true,
    });
  });

  it("classifies supported extensions", () => {
    expect(getFileTypeInfo("clip.mp4").type).toBe("video");
    expect(getFileTypeInfo("song.mp3").type).toBe("audio");
    expect(getFileTypeInfo("document.pdf").type).toBe("pdf");
    expect(getFileTypeInfo("notes.md").type).toBe("text");
    expect(getFileTypeInfo("Program.cs", "application/octet-stream")).toEqual({
      type: "text",
      supportsPreview: true,
      supportsInlineView: true,
    });
  });

  it.each([
    ["part.WRL", "text/plain"],
    ["part.amf", "application/xml"],
    ["packed.amf", "application/zip"],
    ["part.usdz", "application/zip"],
    ["part.usdz", "model/vnd.usdz+zip"],
  ])("opens %s as a model with content type %s", (name, contentType) => {
    expect(getFileTypeInfo(name, contentType)).toEqual({
      type: "model",
      supportsPreview: true,
      supportsInlineView: true,
    });
  });

  it("keeps unsupported documents and archives non-previewable", () => {
    expect(getFileTypeInfo("report.doc")).toMatchObject({
      type: "document",
      supportsPreview: false,
    });
    expect(getFileTypeInfo("logs.zip")).toMatchObject({
      type: "archive",
      supportsPreview: false,
    });
  });

  it("falls back to other for unknown extensions", () => {
    expect(getFileTypeInfo("data.xyz")).toEqual({
      type: "other",
      supportsPreview: false,
      supportsInlineView: false,
    });
  });
});
