import { useCurrentNodeNavigation } from "../../shared/hooks/useCurrentNodeNavigation";
import {
  useDecryptedNode,
  useDecryptedNodes,
} from "../../shared/crypto/useDecryptedNodes";
import React, { useEffect, useMemo } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { toast } from "@shared/ui/notifications";
import { useParams } from "react-router-dom";
import { useTranslation } from "react-i18next";
import { useConfirm } from "material-ui-confirm";
import { useNodesStore } from "../../shared/store/nodesStore";
import {
  loadNode,
  loadRoot,
  resolveRootInBackground,
} from "../../shared/store/nodesActions";
import { useFilesLayout } from "@shared/hooks/useFilesLayout";
import { useFilesData } from "./hooks/useFilesData";
import { useFilesRealtimeEvents } from "./hooks/useFilesRealtimeEvents";
import { useFileSelection } from "@shared/hooks/useFileSelection";
import { invalidateAllFileVersions } from "../../shared/api/queries/fileVersions";
import { useFolderFileList } from "../../shared/hooks/useFileListSource";
import { InterfaceLayoutType } from "../../shared/api/layoutsApi";
import { useAudioPlayerStore } from "../../shared/store/audioPlayerStore";
import {
  selectGallerySmoothTransitions,
  useUserPreferencesStore,
} from "../../shared/store/userPreferencesStore";
import { usePageTitle } from "../../shared/hooks/usePageTitle";
import { usePinnedFolders } from "@shared/dashboard/usePinnedFolders";
import { useFileMoveController } from "./hooks/useFileMoveController";
import { useFileListPageLogic } from "./hooks/useFileListPageLogic";
import { useMountedFolderTiles } from "./hooks/useMountedFolderTiles";
import { useFilesContentOperations } from "./hooks/useFilesContentOperations";
import { useSharedFileUpload } from "./hooks/useSharedFileUpload";
import { useFilesEncryptionController } from "./hooks/useFilesEncryptionController";
import { useFilesSelectionActions } from "./hooks/useFilesSelectionActions";
import { useFilesPageNavigation } from "./hooks/useFilesPageNavigation";
import { FilesPageContent } from "./components/FilesPageContent";
import { FilesPageHeader } from "./components/FilesPageHeader";
import { FilesPageList } from "./components/FilesPageList";
import {
  FilesDropPreparationLoader,
  FilesPageOverlays,
} from "./components/FilesPageOverlays";
import {
  getActiveCurrentNode,
  isHugeFolderCount,
  resolveFilesNodeId,
  shouldRenderFilesList,
} from "./filesPageModel";

export const FilesPage: React.FC = () => {
  const { t } = useTranslation(["files", "common"]);
  const confirm = useConfirm();
  const pinnedFolders = usePinnedFolders();
  const queryClient = useQueryClient();
  const params = useParams<{ nodeId?: string }>();

  const {
    rootNodeId,
    loading: nodeLoading,
    error: nodeError,
    optimisticDeleteFile,
  } = useNodesStore();
  const { currentNode: rawCurrentNode, ancestors: rawAncestors } =
    useCurrentNodeNavigation();
  const currentNode = useDecryptedNode(rawCurrentNode);
  const ancestors = useDecryptedNodes(rawAncestors);

  const routeNodeId = params.nodeId;
  const { layoutType, setLayoutType, tilesSize, viewMode, cycleViewMode } =
    useFilesLayout();

  // Resolve root node ID on cold start (home route with no persisted root)
  useEffect(() => {
    if (routeNodeId || rootNodeId) return;
    void loadRoot({ force: false, loadChildren: false });
  }, [routeNodeId, rootNodeId]);

  // Always keep root node synced with backend resolver (non-blocking).
  useEffect(() => {
    if (routeNodeId) return;
    resolveRootInBackground({
      loadChildren: false,
    });
  }, [routeNodeId, layoutType]);

  const nodeId = resolveFilesNodeId(routeNodeId, rootNodeId);
  const {
    content,
    stats,
    loading: contentLoading,
    error: contentError,
    pagination,
    loadMore,
    childrenTotalCount,
    handleFolderChanged,
    reloadCurrentNode,
  } = useFilesData({
    nodeId,
    layoutType,
    loadNode,
  });
  const loading = nodeLoading || contentLoading;
  const error = nodeError ?? contentError;
  const { breadcrumbs, canGoUp, goUpParentId, handleGoUp, readOnly, received } =
    useFilesPageNavigation(nodeId, rootNodeId, currentNode, ancestors, error);

  const handleRealtimeInvalidate = React.useCallback(() => {
    void invalidateAllFileVersions(queryClient);
    reloadCurrentNode();
  }, [queryClient, reloadCurrentNode]);

  useFilesRealtimeEvents({
    nodeId,
    onInvalidate: handleRealtimeInvalidate,
  });

  const isHugeFolder = isHugeFolderCount(childrenTotalCount);

  useEffect(() => {
    if (!isHugeFolder) return;
    if (layoutType === InterfaceLayoutType.List) return;
    setLayoutType(InterfaceLayoutType.List);
  }, [isHugeFolder, layoutType, setLayoutType]);

  const pageTitle = useMemo(() => {
    const folderName = breadcrumbs.at(-1)?.name;
    const isRoot = !routeNodeId || !canGoUp;

    if (isRoot) {
      return t("title", { ns: "files" });
    }

    return folderName ?? null;
  }, [breadcrumbs, routeNodeId, canGoUp, t]);

  usePageTitle(pageTitle);

  const activeCurrentNode = getActiveCurrentNode(nodeId, currentNode);
  const fileListSource = useFolderFileList({
    content,
    loading,
    error,
    refresh: handleFolderChanged,
    deferContent: true,
  });

  const fileListLogic = useFileListPageLogic({
    source: fileListSource,
    sourceKind: "nodes",
  });

  const {
    tiles,
    pagination: listPagination,
    mountedCount,
  } = useMountedFolderTiles({
    nodeId,
    ready: content !== undefined && !fileListLogic.isContentTransitioning,
    tiles: fileListLogic.tiles,
    pagination,
  });

  const setScanRootNodeId = useAudioPlayerStore((s) => s.setScanRootNodeId);

  useEffect(() => {
    if (!nodeId) return;
    setScanRootNodeId(nodeId);
  }, [nodeId, setScanRootNodeId]);

  const showToast = React.useCallback(
    (message: string, variant: "info" | "error" = "info") => {
      const toastId = `files-upload-${variant}-${message}`;
      if (variant === "error") {
        toast.error(message, { toastId });
        return;
      }

      toast.info(message, { toastId });
    },
    [],
  );

  const encryption = useFilesEncryptionController({
    activeCurrentNode,
    ancestors,
    content,
    nodeId,
    received,
    showToast,
  });

  const fileSelection = useFileSelection();
  const { deselectAll } = fileSelection;

  useEffect(() => {
    deselectAll();
  }, [deselectAll, nodeId]);

  const folderPagination = useMemo(
    () =>
      listPagination && {
        ...listPagination,
        onPaginationModelChange: (model: {
          page: number;
          pageSize: number;
        }) => {
          deselectAll();
          listPagination.onPaginationModelChange(model);
        },
      },
    [deselectAll, listPagination],
  );

  const move = useFileMoveController({
    nodeId,
    tiles,
    selectedIds: fileSelection.selectedIds,
    selectedCount: fileSelection.selectedCount,
    goUpParentId,
    onClipboardSet: fileSelection.deselectAll,
    showToast,
    t,
    readOnly,
  });

  const smoothGalleryTransitions = useUserPreferencesStore(
    selectGallerySmoothTransitions,
  );

  const contentOperations = useFilesContentOperations({
    breadcrumbs,
    content,
    currentFolderEncryptionEnabled:
      encryption.currentFolderEncryptionPolicy.effectiveEnabled,
    ensureCurrentFolderUnlocked: encryption.ensureCurrentFolderUnlocked,
    handleFolderChanged,
    loading,
    nodeId,
    queryClient,
    received,
    reloadCurrentNode,
    showToast,
    t,
  });

  useSharedFileUpload({
    ready: !routeNodeId && currentNode?.id === nodeId && !loading && !error,
    encryptionRequired:
      encryption.currentFolderEncryptionPolicy.effectiveEnabled,
    upload: contentOperations.fileUpload.handleUploadFiles,
  });

  const selectionActions = useFilesSelectionActions({
    activeCurrentNode,
    clipboardCount: move.clipboardCount,
    confirm,
    currentFolderEncrypted:
      encryption.currentFolderEncryptionPolicy.effectiveEnabled,
    currentFolderName: currentNode?.name,
    fileSelection,
    handleCutSelection: move.handleCutSelection,
    handleCopySelection: move.handleCopySelection,
    handlePasteHere: move.handlePasteHere,
    loading,
    nodeId,
    optimisticDeleteFile,
    reloadCurrentNode,
    showToast,
    t,
    tiles,
    readOnly,
    received,
  });

  const shouldRenderFileList = shouldRenderFilesList(error, content);

  return (
    <>
      <FilesDropPreparationLoader fileUpload={contentOperations.fileUpload} />
      <FilesPageContent
        error={error}
        fileUpload={contentOperations.fileUpload}
        header={
          <FilesPageHeader
            breadcrumbs={breadcrumbs}
            canGoUp={canGoUp}
            stats={{ ...stats, folders: stats.folders + mountedCount }}
            contentOperations={contentOperations}
            cycleViewMode={cycleViewMode}
            fileSelection={fileSelection}
            isHugeFolder={isHugeFolder}
            loading={loading}
            move={move}
            nodeId={nodeId}
            pinnedFolders={pinnedFolders}
            onGoHome={encryption.goHome}
            onGoUp={handleGoUp}
            selectionActions={selectionActions}
            tiles={tiles}
            viewMode={viewMode}
            readOnly={readOnly}
            received={received}
          />
        }
        layoutType={layoutType}
        unlockDialogOpen={encryption.unlockDialogOpen}
        readOnly={readOnly}
      >
        <FilesPageList
          content={content}
          contentOperations={contentOperations}
          encryption={encryption}
          error={error}
          fileListLogic={fileListLogic}
          fileSelection={fileSelection}
          layoutType={layoutType}
          pagination={folderPagination}
          onLoadMore={loadMore}
          move={move}
          pinnedFolders={pinnedFolders}
          nodeId={nodeId}
          onNavigateBack={handleGoUp}
          selectionActions={selectionActions}
          shouldRenderFileList={shouldRenderFileList}
          tiles={tiles}
          tilesSize={tilesSize}
          readOnly={readOnly}
          received={received}
        />
      </FilesPageContent>
      <FilesPageOverlays
        encryption={encryption}
        fileUpload={contentOperations.fileUpload}
        handleLightboxDelete={contentOperations.handleLightboxDelete}
        interaction={fileListLogic.interaction}
        move={move}
        nodeId={nodeId}
        smoothGalleryTransitions={smoothGalleryTransitions}
        readOnly={readOnly}
        received={received}
      />
    </>
  );
};
