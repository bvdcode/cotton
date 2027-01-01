import { useEffect } from "react";
import { useQueryClient } from "@tanstack/react-query";
import {
  eventHub,
  FILE_AND_NODE_MUTATION_HUB_METHODS,
  getAffectedNodeIds,
  HUB_METHODS,
  subscribeToPreviewGenerated,
  useFileTreeRealtimeInvalidation,
} from "../../signalr";
import { isJsonObject, type JsonValue } from "../../types/json";
import { updateFolderFilePreviews } from "./folderPreviews";
import {
  invalidateAllFolderListings,
  refreshFolderListings,
} from "./folderRefresh";
import { invalidateLayoutOverview, updateRecentFilePreviews } from "./layouts";
import { invalidateNavigationThrough } from "./nodeNavigation";
import { queryKeys } from "./queryKeys";

export const useFileTreeCacheSync = (enabled: boolean): void => {
  const client = useQueryClient();

  useFileTreeRealtimeInvalidation({
    enabled,
    onInvalidate: () => void invalidateLayoutOverview(client),
  });

  useEffect(() => {
    if (!enabled) {
      return;
    }

    const refreshNavigation = (folder: JsonValue): void => {
      if (isJsonObject(folder) && typeof folder.id === "string") {
        invalidateNavigationThrough(client, folder.id);
      }
    };
    const unsubscribes = [
      eventHub.onConnected((isReconnect) => {
        if (isReconnect) {
          void invalidateAllFolderListings(client);
        }
      }),
      ...FILE_AND_NODE_MUTATION_HUB_METHODS.map((method) =>
        eventHub.on(method, (...args) => {
          for (const nodeId of getAffectedNodeIds(method, args)) {
            void refreshFolderListings(client, nodeId);
          }
        }),
      ),
      eventHub.on(HUB_METHODS.NodeRenamed, refreshNavigation),
      eventHub.on(HUB_METHODS.NodeMetadataUpdated, refreshNavigation),
      eventHub.on(HUB_METHODS.NodeMoved, (move) => {
        if (isJsonObject(move)) {
          refreshNavigation(move.node);
        }
      }),
      eventHub.on(HUB_METHODS.FolderContentsChanged, (...args) => {
        for (const nodeId of getAffectedNodeIds(
          HUB_METHODS.FolderContentsChanged,
          args,
        )) {
          invalidateNavigationThrough(client, nodeId);
        }
        void client.invalidateQueries({
          queryKey: queryKeys.nodeSharing.receivedAll(),
        });
      }),
      subscribeToPreviewGenerated((previews) => {
        updateRecentFilePreviews(client, previews);
        for (const [folderId, files] of previews) {
          updateFolderFilePreviews(client, folderId, files);
        }
      }),
    ];

    return () => {
      for (const unsubscribe of unsubscribes) {
        unsubscribe();
      }
    };
  }, [client, enabled]);
};
