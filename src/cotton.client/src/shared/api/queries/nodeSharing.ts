import {
  useMutation,
  useQuery,
  useQueryClient,
  type QueryClient,
} from "@tanstack/react-query";
import {
  layoutsApi,
  type NodeSharePermission,
  type NodeUserShareDto,
  type ReceivedNodeShareDto,
} from "../layoutsApi";
import { queryKeys } from "./queryKeys";
import { useAuthStore } from "../../store/authStore";

export const invalidateNodeSharingQueries = (
  queryClient: QueryClient,
): void => {
  void queryClient.invalidateQueries({
    queryKey: queryKeys.nodeSharing.all(),
  });
};

export const useReceivedNodeSharesQuery = () => {
  const userId = useAuthStore((state) => state.user?.id ?? "");
  return useQuery<ReceivedNodeShareDto[]>({
    queryKey: queryKeys.nodeSharing.received(userId),
    queryFn: ({ signal }) => layoutsApi.listSharedWithMe(signal),
    enabled: userId.length > 0,
  });
};

export const useGrantedNodeSharesQuery = (nodeId: string) => {
  const userId = useAuthStore((state) => state.user?.id ?? "");
  return useQuery({
    queryKey: queryKeys.nodeSharing.granted(userId),
    queryFn: ({ signal }) => layoutsApi.listGrantedShares(signal),
    enabled: userId.length > 0,
    select: (shares) => shares.filter((share) => share.nodeId === nodeId),
  });
};

export const useNodeSharesQuery = (nodeId: string | null, enabled: boolean) => {
  const userId = useAuthStore((state) => state.user?.id ?? "");
  return useQuery<NodeUserShareDto[]>({
    queryKey: queryKeys.nodeSharing.node(nodeId ?? "", userId),
    queryFn: ({ signal }) => layoutsApi.listNodeShares(nodeId ?? "", signal),
    enabled: enabled && nodeId !== null && userId.length > 0,
  });
};

interface NodeShareInput {
  username: string;
  permission: NodeSharePermission;
}

export const useSetNodeShareMutation = (nodeId: string) => {
  const queryClient = useQueryClient();
  const userId = useAuthStore((state) => state.user?.id ?? "");
  return useMutation({
    mutationFn: ({ username, permission }: NodeShareInput) =>
      layoutsApi.setNodeShare(nodeId, username, permission),
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: queryKeys.nodeSharing.node(nodeId, userId),
        }),
        queryClient.invalidateQueries({
          queryKey: queryKeys.nodeSharing.granted(userId),
        }),
      ]);
    },
  });
};

export const useRemoveNodeShareMutation = (nodeId: string) => {
  const queryClient = useQueryClient();
  const userId = useAuthStore((state) => state.user?.id ?? "");
  return useMutation({
    mutationFn: (userIdToRemove: string) =>
      layoutsApi.removeNodeShare(nodeId, userIdToRemove),
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({
          queryKey: queryKeys.nodeSharing.node(nodeId, userId),
        }),
        queryClient.invalidateQueries({
          queryKey: queryKeys.nodeSharing.granted(userId),
        }),
      ]);
    },
  });
};

export const useLeaveNodeShareMutation = () => {
  const queryClient = useQueryClient();
  const userId = useAuthStore((state) => state.user?.id ?? "");
  return useMutation({
    mutationFn: (share: NodeUserShareDto) =>
      layoutsApi.removeNodeShare(share.nodeId, share.userId),
    onSuccess: async (_, share) => {
      const key = queryKeys.nodeSharing.received(userId);
      queryClient.setQueryData<ReceivedNodeShareDto[]>(key, (current) =>
        current?.filter((item) => item.id !== share.id),
      );
      await queryClient.invalidateQueries({ queryKey: key });
    },
  });
};
