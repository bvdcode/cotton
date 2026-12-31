import { queryOptions, type QueryClient } from "@tanstack/react-query";
import { sharedLinksApi } from "../sharedLinksApi";
import { queryKeys } from "./queryKeys";

export type SharedLinksSnapshot = Awaited<
  ReturnType<typeof sharedLinksApi.list>
>;

export const sharedLinksQueryOptions = (
  userId: string,
  includeExpired: boolean,
) =>
  queryOptions({
    queryKey: queryKeys.sharedLinks.list(userId, includeExpired),
    queryFn: ({ signal }) => sharedLinksApi.list(includeExpired, signal),
  });

export const getSharedLinksServerTime = (
  snapshot: SharedLinksSnapshot,
  clock: number,
): number => snapshot.serverTime + Math.max(0, clock - snapshot.receivedAt);

export const invalidateSharedLinksQueries = (
  queryClient: QueryClient,
): Promise<void> =>
  queryClient.invalidateQueries({ queryKey: queryKeys.sharedLinks.all() });
