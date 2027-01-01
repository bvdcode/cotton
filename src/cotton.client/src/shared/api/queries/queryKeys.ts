import type { DirectoryListingOptions } from "../types/DirectoryListingOptions";
import type { ShareLinkTarget } from "../../types/share";
import type { ShareLinkSettings } from "../../utils/createShareLink";

const notificationsRoot = ["notifications"] as const;
const layoutsRoot = ["layouts"] as const;
const adminRoot = ["admin"] as const;
const audioRoot = ["audio"] as const;
const trashRoot = ["trash"] as const;
const serverSettingsRoot = ["serverSettings"] as const;
const storageQuotaRoot = ["storageQuota"] as const;
const fileVersionsRoot = ["fileVersions"] as const;
const oidcRoot = ["oidc"] as const;
const nodeChildrenRoot = ["nodeChildren"] as const;
const nodeSharingRoot = ["nodeSharing"] as const;
const shareLinkRoot = ["shareLink"] as const;
const sharedLinksRoot = ["sharedLinks"] as const;

export const queryKeys = {
  nodeNavigation: {
    all: () => ["nodeNavigation"] as const,
    view: (nodeId: string, userId: string) =>
      ["nodeNavigation", nodeId, userId] as const,
    root: (userId: string) => ["nodeRoot", userId] as const,
  },
  nodeChildren: {
    all: (nodeId: string) => [...nodeChildrenRoot, nodeId] as const,
    overview: (nodeId: string, userId: string, pageSize: number) =>
      [
        ...queryKeys.nodeChildren.all(nodeId),
        userId,
        "overview",
        pageSize,
      ] as const,
    page: (
      nodeId: string,
      userId: string,
      page: number,
      listing: DirectoryListingOptions = {},
    ) =>
      [
        ...queryKeys.nodeChildren.all(nodeId),
        userId,
        "page",
        page,
        listing,
      ] as const,
    tiles: (nodeId: string, userId: string) =>
      [...queryKeys.nodeChildren.all(nodeId), userId, "tiles"] as const,
    complete: (nodeId: string, userId: string) =>
      [...queryKeys.nodeChildren.all(nodeId), userId, "complete"] as const,
    folderInfo: (nodeId: string, userId: string) =>
      [...queryKeys.nodeChildren.all(nodeId), userId, "folderInfo"] as const,
    folderSizes: (nodeId: string, userId: string) =>
      [...queryKeys.nodeChildren.all(nodeId), userId, "folderSizes"] as const,
  },
  nodeSharing: {
    all: () => nodeSharingRoot,
    receivedAll: () => [...nodeSharingRoot, "received"] as const,
    received: (userId: string) =>
      [...nodeSharingRoot, "received", userId] as const,
    granted: (userId: string) =>
      [...nodeSharingRoot, "granted", userId] as const,
    node: (nodeId: string, userId: string) =>
      [...nodeSharingRoot, "node", nodeId, userId] as const,
  },
  sharedLinks: {
    all: () => sharedLinksRoot,
    user: (userId: string) => [...sharedLinksRoot, userId] as const,
    list: (userId: string, includeExpired: boolean) =>
      [...sharedLinksRoot, userId, includeExpired] as const,
  },
  shareLink: (
    target: ShareLinkTarget,
    settings: ShareLinkSettings,
    replacedToken?: string,
  ) =>
    [
      ...shareLinkRoot,
      target.kind,
      target.id,
      settings,
      replacedToken,
    ] as const,
  notifications: {
    all: () => notificationsRoot,
    list: (filters: { unreadOnly: boolean }) =>
      [...notificationsRoot, "list", filters] as const,
    unreadCount: () => [...notificationsRoot, "unreadCount"] as const,
  },
  layouts: {
    all: () => layoutsRoot,
    root: () => [...layoutsRoot, "root"] as const,
    stats: (layoutId: string) => [...layoutsRoot, "stats", layoutId] as const,
    recentAll: () => [...layoutsRoot, "recent"] as const,
    recentFiltered: (
      layoutId: string,
      count: number,
      contentTypes: readonly string[],
      excludedContentTypes: readonly string[],
      excludeClientEncrypted: boolean,
    ) =>
      [
        ...queryKeys.layouts.recentAll(),
        layoutId,
        count,
        contentTypes,
        excludedContentTypes,
        excludeClientEncrypted,
      ] as const,
    pinnedFoldersAll: () => [...layoutsRoot, "pinned-folders"] as const,
    pinnedFolders: (nodeIds: readonly string[]) =>
      [...queryKeys.layouts.pinnedFoldersAll(), nodeIds] as const,
  },
  admin: {
    all: () => adminRoot,
    users: {
      all: () => [...adminRoot, "users"] as const,
      list: (filters: { withStorage: boolean }) =>
        [...adminRoot, "users", "list", filters] as const,
    },
    gcTimeline: {
      all: () => [...adminRoot, "gcTimeline"] as const,
      detail: (params: { bucket: string; fromUtc?: string; toUtc?: string }) =>
        [...adminRoot, "gcTimeline", params] as const,
    },
    latestDbBackup: () => [...adminRoot, "latestDbBackup"] as const,
    databaseBackupHistory: () =>
      [...adminRoot, "databaseBackupHistory"] as const,
    securityDiagnostics: () => [...adminRoot, "securityDiagnostics"] as const,
    vectorExtensionStatus: () =>
      [...adminRoot, "vectorExtensionStatus"] as const,
    computationStatus: () => [...adminRoot, "computation-status"] as const,
  },
  audio: {
    all: () => audioRoot,
    trackLyrics: (params: { folderNodeId: string; trackName: string }) =>
      [...audioRoot, "trackLyrics", params] as const,
  },
  trash: {
    all: () => trashRoot,
    root: () => [...trashRoot, "root"] as const,
    meta: (nodeId: string) => [...trashRoot, "meta", nodeId] as const,
    children: {
      all: (nodeId: string) => [...trashRoot, "children", nodeId] as const,
      complete: (nodeId: string, depth: number) =>
        [...trashRoot, "children", nodeId, "complete", depth] as const,
      page: (
        nodeId: string,
        params: { page: number; pageSize: number; depth: number },
      ) => [...trashRoot, "children", nodeId, params] as const,
    },
  },
  serverSettings: {
    all: () => serverSettingsRoot,
    publicBaseUrl: () => [...serverSettingsRoot, "publicBaseUrl"] as const,
  },
  storageQuota: {
    all: () => storageQuotaRoot,
    current: () => [...storageQuotaRoot, "current"] as const,
  },
  fileVersions: {
    all: () => fileVersionsRoot,
    list: (fileId: string) => [...fileVersionsRoot, "list", fileId] as const,
  },
  oidc: {
    all: () => oidcRoot,
    publicProviders: () => [...oidcRoot, "providers", "public"] as const,
    adminProviders: () => [...oidcRoot, "providers", "admin"] as const,
    links: () => [...oidcRoot, "links"] as const,
  },
} as const;
