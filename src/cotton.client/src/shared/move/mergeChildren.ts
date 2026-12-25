import { filesApi, type DuplicateFilePair } from "../api/filesApi";
import { fetchAllRawNodeChildren } from "../api/nodeChildren";
import type { NodeFileManifestDto } from "../api/nodesApi";
import { isFileEncrypted } from "../crypto/metadataFlags";
import type { MoveClipboardItem } from "../store/moveClipboardStore";
import { getFileNameKey } from "../utils/fileNameUtils";

const MERGE_BATCH_SIZE = 1000;

function duplicatePairs(
  sources: NodeFileManifestDto[],
  targets: Map<string, NodeFileManifestDto>,
  start: number,
): DuplicateFilePair[] {
  const files: DuplicateFilePair[] = [];
  const end = Math.min(sources.length, start + MERGE_BATCH_SIZE);
  for (let i = start; i < end; i++) {
    const file = sources[i];
    if (!file.fileManifestId || isFileEncrypted(file.metadata)) {
      break;
    }
    const target = targets.get(getFileNameKey(file.name));
    if (
      target?.fileManifestId !== file.fileManifestId ||
      target.id === file.id
    ) {
      break;
    }
    files.push({
      sourceId: file.id,
      targetId: target.id,
      fileManifestId: file.fileManifestId,
    });
  }
  return files;
}

export async function* mergeChildren(
  sourceParentId: string,
  targetParentId: string,
  removeSource: boolean,
): AsyncGenerator<{ child: MoveClipboardItem; hasMore: boolean }> {
  const { content } = await fetchAllRawNodeChildren(sourceParentId);
  const { nodes, files } = content;
  for (const [index, node] of nodes.entries()) {
    yield {
      child: { id: node.id, kind: "folder", sourceParentId },
      hasMore: index < nodes.length - 1 || files.length > 0,
    };
  }

  let targets: Map<string, NodeFileManifestDto> | undefined;
  let index = 0;
  while (index < files.length) {
    if (
      !targets &&
      files[index].fileManifestId &&
      !isFileEncrypted(files[index].metadata)
    ) {
      const response = await fetchAllRawNodeChildren(targetParentId);
      targets = new Map(
        response.content.files.map((file) => [getFileNameKey(file.name), file]),
      );
    }
    const pairs = targets ? duplicatePairs(files, targets, index) : [];
    if (pairs.length > 0) {
      const merged = await filesApi.mergeDuplicates({
        sourceParentId,
        targetParentId,
        files: pairs,
        removeSource,
      });
      index += merged;
      if (merged === pairs.length) {
        continue;
      }
    }
    const file = files[index++];
    yield {
      child: { id: file.id, kind: "file", sourceParentId, file },
      hasMore: index < files.length,
    };
  }
}
