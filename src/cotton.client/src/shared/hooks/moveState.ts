import type { NodeDto, ReceivedNodeShareDto } from "../api/layoutsApi";
import { queryClient } from "../api/queries/queryClient";
import { queryKeys } from "../api/queries/queryKeys";
import { useAuthStore } from "../store/authStore";
import { nodesApi } from "../api/nodesApi";
import { isAxiosError } from "../api/httpClient";
import { getFolderEncryptionPolicyState, isFileEncrypted } from "../crypto";
import type { MoveClipboardItem } from "../store/moveClipboardStore";
import { isJsonObject, type JsonValue } from "../types/json";

export const extractErrorMessage = <T>(error: T): string | null => {
  if (!isAxiosError<JsonValue>(error)) return null;
  const data = error.response?.data;
  if (data !== undefined && isJsonObject(data)) {
    if (typeof data.message === "string" && data.message.length > 0) {
      return data.message;
    }
  }
  return null;
};

const isReceivedFolder = (lineage: readonly NodeDto[]): boolean => {
  const received = queryClient.getQueryData<ReceivedNodeShareDto[]>(
    queryKeys.nodeSharing.received(useAuthStore.getState().user?.id ?? ""),
  );
  return lineage.some((folder) =>
    received?.some((share) => share.nodeId === folder.id),
  );
};

export const getMoveTarget = async (
  nodeId: string,
): Promise<{
  node: NodeDto;
  encryptsNewFiles: boolean;
  ancestors: NodeDto[];
}> => {
  const [node, ancestors] = await Promise.all([
    nodesApi.getNode(nodeId),
    nodesApi.getAncestors(nodeId),
  ]);
  const encryptsNewFiles = getFolderEncryptionPolicyState(
    node,
    ancestors,
  ).effectiveEnabled;
  if (encryptsNewFiles && isReceivedFolder([...ancestors, node])) {
    throw new Error("Encrypted folders accept files only from their owner");
  }
  return { node, ancestors, encryptsNewFiles };
};

export const needsEncryptionAfterMove = (item: MoveClipboardItem): boolean =>
  item.kind === "file" &&
  item.file !== undefined &&
  !isFileEncrypted(item.file.metadata);

export const needsDecryptionAfterMove = (item: MoveClipboardItem): boolean =>
  item.kind === "file" &&
  item.file !== undefined &&
  isFileEncrypted(item.file.metadata);
