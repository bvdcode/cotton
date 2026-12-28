import { useEffect, useRef } from "react";
import {
  getAffectedNodeIds,
  type HubMethod,
  useFileTreeRealtimeInvalidation,
} from "../../../shared/signalr";
import { useAuth } from "../../../features/auth";
import type { JsonValue } from "../../../shared/types/json";

interface UseFilesRealtimeEventsOptions {
  nodeId: string | null;
  onInvalidate: () => void;
}

export const shouldInvalidateCurrentNode = (
  method: HubMethod,
  args: JsonValue[],
  currentNodeId: string | null,
): boolean => {
  if (!currentNodeId) {
    return false;
  }

  const affectedNodeIds = getAffectedNodeIds(method, args);
  return affectedNodeIds.has(currentNodeId);
};

export function useFilesRealtimeEvents({
  nodeId,
  onInvalidate,
}: UseFilesRealtimeEventsOptions): void {
  const { isAuthenticated } = useAuth();

  const nodeIdRef = useRef<string | null>(nodeId);
  useEffect(() => {
    nodeIdRef.current = nodeId;
  }, [nodeId]);

  useFileTreeRealtimeInvalidation({
    enabled: isAuthenticated,
    onInvalidate,
    shouldInvalidate: (method, args) =>
      shouldInvalidateCurrentNode(method, args, nodeIdRef.current),
  });
}
