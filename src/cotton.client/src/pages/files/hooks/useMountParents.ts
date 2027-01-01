import { useQuery } from "@tanstack/react-query";
import { useMemo } from "react";
import type { NodeDto } from "@shared/api/layoutsApi";
import { nodeNavigationOptions } from "@shared/api/queries/nodeNavigation";
import { queryClient } from "@shared/api/queries/queryClient";
import { useDecryptedNodes } from "@shared/crypto/useDecryptedNodes";
import { useAuthStore } from "@shared/store/authStore";

const noParents: NodeDto[] = [];

export const useMountParents = (mountParentId: string | null): NodeDto[] => {
  const userId = useAuthStore((state) => state.user?.id ?? "");
  const navigation = useQuery(
    {
      ...nodeNavigationOptions(mountParentId ?? "", userId),
      enabled: mountParentId !== null && userId.length > 0,
    },
    queryClient,
  ).data;
  const parents = useMemo(
    () =>
      mountParentId !== null && navigation
        ? [...navigation.ancestors, navigation.node]
        : noParents,
    [mountParentId, navigation],
  );
  return useDecryptedNodes(parents);
};
