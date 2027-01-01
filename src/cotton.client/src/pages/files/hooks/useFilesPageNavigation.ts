import { useCallback, useMemo } from "react";
import { useNavigate } from "react-router-dom";
import type { NodeDto } from "@shared/api/layoutsApi";
import { getFolderEncryptionPolicyState } from "@shared/crypto/metadataFlags";
import { getGoUpParentId } from "../filesPageModel";
import { buildSharedBreadcrumbs } from "../utils/nodeUtils";
import { useSharedFolderAccess } from "./useSharedFolderAccess";

export const useFilesPageNavigation = (
  nodeId: string | null,
  rootNodeId: string | null,
  currentNode: NodeDto | null,
  ancestors: NodeDto[],
  error: string | null,
) => {
  const navigate = useNavigate();
  const sharedAccess = useSharedFolderAccess(
    nodeId,
    rootNodeId,
    currentNode,
    ancestors,
    error,
  );
  const received = sharedAccess.isShared !== false;
  const readOnly =
    received &&
    (!sharedAccess.canEdit ||
      getFolderEncryptionPolicyState(currentNode, ancestors).effectiveEnabled);
  const breadcrumbs = useMemo(
    () =>
      buildSharedBreadcrumbs(
        ancestors,
        currentNode,
        sharedAccess.sharedRoot?.nodeId ?? null,
      ),
    [ancestors, currentNode, sharedAccess.sharedRoot?.nodeId],
  );
  const atSharedRoot =
    nodeId !== null && sharedAccess.sharedRoot?.nodeId === nodeId;
  const handleGoUp = useCallback(() => {
    if (atSharedRoot) {
      navigate("/shared?tab=shared-with-me");
      return;
    }
    if (ancestors.length === 0) {
      navigate("/files");
      return;
    }
    navigate(`/files/${ancestors[ancestors.length - 1].id}`);
  }, [ancestors, atSharedRoot, navigate]);
  return {
    breadcrumbs,
    canGoUp: ancestors.length > 0 || atSharedRoot,
    goUpParentId: getGoUpParentId(ancestors),
    handleGoUp,
    readOnly,
    received,
  };
};
