import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { filesApi } from "../api/filesApi";
import { nodesApi } from "../api/nodesApi";
import { ENCRYPTED_FLAG_KEY } from "../crypto/fileCipher";
import { TransferFixture } from "./folderMergeFixtures";
import { mergeChildren } from "./mergeChildren";

let fixture: TransferFixture;

beforeEach(() => {
  fixture = new TransferFixture();
  fixture.folder("source", null);
  fixture.folder("target", null);
  vi.spyOn(nodesApi, "getChildren").mockImplementation(fixture.getChildren);
});

afterEach(() => vi.restoreAllMocks());

function pair(name: string) {
  const source = fixture.file(name, "source");
  const target = fixture.file(`old-${name}`, "target", name);
  source.fileManifestId = target.fileManifestId = `manifest-${name}`;
  return { source, target };
}

describe("merge child order", () => {
  it("batches long runs of duplicates and reads the destination once", async () => {
    for (let index = 0; index < 1001; index++) {
      pair(String(index));
    }
    const merge = vi
      .spyOn(filesApi, "mergeDuplicates")
      .mockImplementation(async ({ files }) => files.length);
    const children = mergeChildren("source", "target", false);
    expect((await children.next()).done).toBe(true);
    expect(merge.mock.calls.map(([batch]) => batch.files.length)).toEqual([
      1000, 1,
    ]);
    expect(fixture.getChildren).toHaveBeenCalledTimes(2);
  });

  it("stops at the first protected file and does not process later files after cancel", async () => {
    pair("first");
    pair("protected");
    pair("later");
    const merge = vi.spyOn(filesApi, "mergeDuplicates").mockResolvedValue(1);
    const children = mergeChildren("source", "target", true);
    expect((await children.next()).value).toMatchObject({
      child: { id: "protected" },
      hasMore: true,
    });
    await children.return(undefined);
    expect(merge).toHaveBeenCalledOnce();
  });

  it("routes different content, encrypted files and unmatched names through normal transfer", async () => {
    pair("different").target.fileManifestId = "different-content";
    pair("opaque").source.metadata = { [ENCRYPTED_FLAG_KEY]: "true" };
    pair("renamed").target.name = "original";
    const merge = vi.spyOn(filesApi, "mergeDuplicates");
    const ids: string[] = [];
    for await (const { child } of mergeChildren("source", "target", true)) {
      ids.push(child.id);
    }
    expect(ids).toEqual(["different", "opaque", "renamed"]);
    expect(merge).not.toHaveBeenCalled();
  });
});
