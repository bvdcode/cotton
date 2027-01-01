import { useEffect, useMemo } from "react";
import type { NodeDto, ReceivedNodeShareDto } from "@shared/api/layoutsApi";
import { useReceivedNodeSharesQuery } from "@shared/api/queries/nodeSharing";

interface SharedFolderAccess {
  isShared: boolean | undefined;
  sharedRoot: ReceivedNodeShareDto | null;
  canEdit: boolean;
}

const noAccess = { sharedRoot: null, canEdit: false };

export const useSharedFolderAccess = (
  nodeId: string | null,
  rootNodeId: string | null,
  currentNode: NodeDto | null,
  ancestors: readonly NodeDto[],
  error: string | null,
): SharedFolderAccess => {
  const received = useReceivedNodeSharesQuery();
  const { refetch } = received;
  const access = useMemo<SharedFolderAccess>(() => {
    const uppermost = ancestors[0] ?? currentNode;
    if (nodeId === rootNodeId || uppermost?.id === rootNodeId) {
      return { isShared: false, ...noAccess };
    }
    if (received.isPending || received.isError) {
      return { isShared: undefined, ...noAccess };
    }

    const receivedByNode = new Map(
      (received.data ?? []).map((share) => [share.nodeId, share]),
    );
    if (!currentNode || currentNode.id !== nodeId) {
      const directShare = nodeId ? receivedByNode.get(nodeId) : undefined;
      return {
        isShared: directShare ? true : undefined,
        sharedRoot: directShare ?? null,
        canEdit: directShare?.permission === "Editor",
      };
    }
    const chain = [...ancestors, currentNode];
    const sharedRoot = chain.find((node) => receivedByNode.has(node.id));
    if (sharedRoot) {
      return {
        isShared: true,
        sharedRoot: receivedByNode.get(sharedRoot.id) ?? null,
        canEdit: chain.some(
          (node) => receivedByNode.get(node.id)?.permission === "Editor",
        ),
      };
    }
    return { isShared: error ? undefined : false, ...noAccess };
  }, [
    ancestors,
    currentNode,
    error,
    nodeId,
    received.data,
    received.isError,
    received.isPending,
    rootNodeId,
  ]);

  useEffect(() => {
    if (error && access.isShared) {
      void refetch();
    }
  }, [access.isShared, error, refetch]);

  return access;
};
