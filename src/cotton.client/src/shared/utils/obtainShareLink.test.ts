import { expect, it } from "vitest";
import type { SharedLink } from "../api/sharedLinksApi";
import { findReusableShareLink } from "./obtainShareLink";

const dayMinutes = 24 * 60;
const serverTime = Date.parse("2026-12-31T00:00:00Z");
const after = (days: number): string =>
  new Date(serverTime + days * dayMinutes * 60_000).toISOString();

const target = { kind: "folder", id: "folder-1", name: "Holiday" } as const;
const settings = {
  minutes: 30 * dayMinutes,
  name: "",
  allowUpload: false,
  hideFolderContent: false,
};
const link: SharedLink = {
  id: "link-1",
  kind: "Folder",
  targetId: target.id,
  token: "holiday",
  name: "Holiday",
  sharedName: "Holiday",
  createdAt: after(-1),
  updatedAt: after(-1),
  expiresAt: after(29),
  allowUpload: false,
  hideFolderContent: false,
  deleteAfterUse: false,
  metadata: {},
};
const find = (changes: Partial<typeof link>, minutes: number | null) =>
  findReusableShareLink(
    { links: [{ ...link, ...changes }], serverTime, receivedAt: 0 },
    target,
    { ...settings, minutes },
  );

it.each([
  ["a recent link", {}, settings.minutes],
  [
    "a link with just enough time left",
    { expiresAt: after(27) },
    settings.minutes,
  ],
  ["a link that never expires", { expiresAt: null }, null],
])("reuses %s", (_, changes, minutes) => {
  expect(find(changes, minutes)?.token).toBe("holiday");
});

it.each([
  ["another target", { targetId: "folder-2" }, settings.minutes],
  ["a link made before a rename", { sharedName: "Draft" }, settings.minutes],
  ["a one-time link", { deleteAfterUse: true }, settings.minutes],
  ["a link that accepts uploads", { allowUpload: true }, settings.minutes],
  ["a link that ends too soon", { expiresAt: after(26) }, settings.minutes],
  ["a link that lives longer", { expiresAt: after(31) }, settings.minutes],
  ["an endless link for a limited one", { expiresAt: null }, settings.minutes],
  ["a limited link for an endless one", {}, null],
])("does not reuse %s", (_, changes, minutes) => {
  expect(find(changes, minutes)).toBeUndefined();
});
