import { layoutsApi, type ReceivedNodeShareDto } from "../api/layoutsApi";
import { queryClient } from "../api/queries/queryClient";
import { queryKeys } from "../api/queries/queryKeys";
import { useAuthStore } from "./authStore";

const receivedKey = () =>
  queryKeys.nodeSharing.received(useAuthStore.getState().user?.id ?? "");

const replaceShare = async (
  nodeId: string,
  update: (share: ReceivedNodeShareDto) => ReceivedNodeShareDto,
): Promise<void> => {
  const queryKey = receivedKey();
  await queryClient.cancelQueries({ queryKey });
  queryClient.setQueryData<ReceivedNodeShareDto[]>(queryKey, (shares) =>
    shares?.map((share) => (share.nodeId === nodeId ? update(share) : share)),
  );
};

export const getFoldersMountedIn = (parentId: string): ReceivedNodeShareDto[] =>
  (
    queryClient.getQueryData<ReceivedNodeShareDto[]>(receivedKey()) ?? []
  ).filter((share) => share.mountParentId === parentId);

export const isMountedIn = (nodeId: string, parentId: string): boolean =>
  getFoldersMountedIn(parentId).some((share) => share.nodeId === nodeId);

export const mountSharedFolder = async (
  nodeId: string,
  parentId: string,
  name?: string,
): Promise<void> => {
  const mounted = await layoutsApi.mountSharedNode(nodeId, parentId, name);
  await replaceShare(nodeId, () => mounted);
};

export const unmountSharedFolder = async (nodeId: string): Promise<void> => {
  await layoutsApi.unmountSharedNode(nodeId);
  await replaceShare(nodeId, (share) => ({
    ...share,
    mountParentId: null,
    mountName: null,
  }));
};
