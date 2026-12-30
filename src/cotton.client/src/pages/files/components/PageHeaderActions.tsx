import type { PointerEvent, ReactElement } from "react";
import { Box, Zoom } from "@mui/material";
import {
  ArrowUpward,
  Home,
  CheckBox,
  CheckBoxOutlineBlank,
  CreateNewFolder,
  Deselect,
  NoteAdd,
  SelectAll,
  UploadFile,
} from "@mui/icons-material";
import type { useTranslation } from "react-i18next";
import type { PageHeaderProps, PageHeaderActionItem } from "./PageHeader";
import type { useLongPress } from "@shared/hooks/useLongPress";
import { HoldBubbles } from "@shared/ui/HoldBubbles";

type PageHeaderActionFactoryOptions = Pick<
  PageHeaderProps,
  | "canGoUp"
  | "customActionItems"
  | "primaryActionItems"
  | "goUpDropHandlers"
  | "isCreatingFile"
  | "isCreatingFolder"
  | "loading"
  | "onDeselectAll"
  | "onGoUp"
  | "onNewFileClick"
  | "onNewFolderClick"
  | "onSelectAll"
  | "onToggleSelectionMode"
  | "onUploadClick"
  | "onViewModeCycle"
  | "selectedCount"
  | "selectionMode"
  | "showNewFile"
  | "showNewFolder"
  | "showUpload"
  | "showViewModeToggle"
> & {
  goUpHold: ReturnType<typeof useLongPress>;
  nextViewTitleKey: string;
  t: ReturnType<typeof useTranslation>["t"];
  viewIcon: ReactElement;
};

export const buildPageHeaderActions = (
  options: PageHeaderActionFactoryOptions,
): PageHeaderActionItem[] => {
  const actions: PageHeaderActionItem[] = [
    createGoUpAction(
      options.canGoUp,
      options.loading,
      options.onGoUp,
      options.t,
      options.goUpDropHandlers,
      options.goUpHold,
    ),
  ];
  actions.push(...(options.primaryActionItems ?? []));

  appendCreationActions(actions, {
    isCreatingFile: options.isCreatingFile,
    isCreatingFolder: options.isCreatingFolder,
    loading: options.loading,
    onNewFileClick: options.onNewFileClick,
    onNewFolderClick: options.onNewFolderClick,
    onUploadClick: options.onUploadClick,
    showNewFile: options.showNewFile,
    showNewFolder: options.showNewFolder,
    showUpload: options.showUpload,
    t: options.t,
  });
  appendViewModeAction(
    actions,
    options.showViewModeToggle ?? true,
    options.onViewModeCycle,
    options.nextViewTitleKey,
    options.viewIcon,
    options.t,
  );
  appendSelectionActions(actions, {
    onDeselectAll: options.onDeselectAll,
    onSelectAll: options.onSelectAll,
    onToggleSelectionMode: options.onToggleSelectionMode,
    selectedCount: options.selectedCount,
    selectionMode: options.selectionMode,
    t: options.t,
  });

  return options.customActionItems?.length
    ? [...actions, ...options.customActionItems]
    : actions;
};

const createGoUpAction = (
  canGoUp: boolean,
  loading: boolean,
  onGoUp: () => void,
  t: ReturnType<typeof useTranslation>["t"],
  goUpDropHandlers: PageHeaderProps["goUpDropHandlers"],
  hold: ReturnType<typeof useLongPress>,
): PageHeaderActionItem => ({
  key: "go-up",
  icon: <ArrowUpward />,
  hold: {
    ...hold,
    icon: <Home />,
    title: t("routes:home"),
    hint: t("actions.goUpHoldHint"),
  },
  title: t("actions.goUp"),
  onClick: onGoUp,
  disabled: loading || !canGoUp,
  onDragOver: goUpDropHandlers?.onDragOver,
  onDragLeave: goUpDropHandlers?.onDragLeave,
  onDrop: goUpDropHandlers?.onDrop,
  dropActive: goUpDropHandlers?.active,
});

export const buildActionIcon = (
  { icon, hold }: PageHeaderActionItem,
  duration: number,
) => {
  if (!hold) {
    return icon;
  }

  return (
    <Box sx={{ display: "inline-flex", position: "relative" }}>
      <Zoom in={!hold.ready} timeout={duration} appear={false}>
        {icon}
      </Zoom>
      <Zoom in={hold.ready} timeout={duration}>
        <Box sx={{ display: "inline-flex", position: "absolute", inset: 0 }}>
          {hold.icon}
        </Box>
      </Zoom>
      <HoldBubbles
        origin={hold.origin}
        active={hold.pressing}
        ready={hold.ready}
      />
    </Box>
  );
};

export const getActionTitle = ({ title, hold }: PageHeaderActionItem) =>
  hold?.ready ? hold.title : title;

export const buildHoldReleaseHandler =
  ({ hold }: PageHeaderActionItem, onActivated: () => void) =>
  (event: PointerEvent<HTMLElement>) => {
    hold?.handlers.onPointerUp(event);
    if (hold?.ready) {
      onActivated();
    }
  };

type CreationActionOptions = Pick<
  PageHeaderActionFactoryOptions,
  | "isCreatingFile"
  | "isCreatingFolder"
  | "loading"
  | "onNewFileClick"
  | "onNewFolderClick"
  | "onUploadClick"
  | "showNewFile"
  | "showNewFolder"
  | "showUpload"
  | "t"
>;

const appendCreationActions = (
  actions: PageHeaderActionItem[],
  options: CreationActionOptions,
) => {
  if (options.showUpload && options.onUploadClick) {
    actions.push({
      key: "upload",
      icon: <UploadFile />,
      title: options.t("actions.upload"),
      onClick: options.onUploadClick,
      disabled: options.loading,
    });
  }

  if (options.showNewFile && options.onNewFileClick) {
    actions.push({
      key: "new-markdown-file",
      icon: <NoteAdd />,
      title: options.t("actions.newMarkdownFile"),
      onClick: options.onNewFileClick,
      disabled: options.loading || options.isCreatingFile,
    });
  }

  if (options.showNewFolder && options.onNewFolderClick) {
    actions.push({
      key: "new-folder",
      icon: <CreateNewFolder />,
      title: options.t("actions.newFolder"),
      onClick: options.onNewFolderClick,
      disabled: options.loading || options.isCreatingFolder,
    });
  }
};

const appendViewModeAction = (
  actions: PageHeaderActionItem[],
  showViewModeToggle: boolean,
  onViewModeCycle: () => void,
  nextViewTitleKey: string,
  viewIcon: ReactElement,
  t: ReturnType<typeof useTranslation>["t"],
) => {
  if (!showViewModeToggle) {
    return;
  }

  actions.push({
    key: "view-mode",
    icon: viewIcon,
    title: t(nextViewTitleKey),
    onClick: onViewModeCycle,
    disabled: false,
  });
};

type SelectionActionOptions = Pick<
  PageHeaderActionFactoryOptions,
  | "onDeselectAll"
  | "onSelectAll"
  | "onToggleSelectionMode"
  | "selectedCount"
  | "selectionMode"
  | "t"
>;

const appendSelectionActions = (
  actions: PageHeaderActionItem[],
  options: SelectionActionOptions,
) => {
  if (options.onToggleSelectionMode) {
    actions.push({
      key: "selection-mode",
      icon: options.selectionMode ? <CheckBox /> : <CheckBoxOutlineBlank />,
      title: options.t(
        options.selectionMode ? "selection.exit" : "selection.enter",
      ),
      onClick: options.onToggleSelectionMode,
      disabled: false,
      active: options.selectionMode,
    });
  }

  if (options.selectionMode && options.onSelectAll) {
    actions.push({
      key: "select-all",
      icon: <SelectAll />,
      title: options.t("selection.selectAll"),
      onClick: options.onSelectAll,
      disabled: false,
    });
  }

  if (
    options.selectionMode &&
    (options.selectedCount ?? 0) > 0 &&
    options.onDeselectAll
  ) {
    actions.push({
      key: "deselect-all",
      icon: <Deselect />,
      title: options.t("selection.deselectAll"),
      onClick: options.onDeselectAll,
      disabled: false,
    });
  }
};

export const buildStatsSummary = (
  stats: PageHeaderProps["stats"],
  statsNamespace: string,
  t: ReturnType<typeof useTranslation>["t"],
): string | null => {
  const parts: string[] = [];

  if (stats.folders > 0) {
    parts.push(
      t("stats.folders", { ns: statsNamespace, count: stats.folders }),
    );
  }

  if (stats.files > 0) {
    parts.push(t("stats.files", { ns: statsNamespace, count: stats.files }));
  }

  if (parts.length === 0) {
    return null;
  }

  return parts.join(t("stats.separator", { ns: statsNamespace }));
};

export function buildPageHeaderMeta(
  stats: PageHeaderProps["stats"],
  summary: string | null,
  isSizeCalculating: boolean,
  selectionMode: boolean,
  selectedCount: number,
) {
  const showSize =
    stats.sizeBytes > 0 || stats.folders > 0 || isSizeCalculating;
  const showSelectionCount = selectionMode && selectedCount > 0;
  const showStatistics = Boolean(summary) || showSize;
  return {
    showSize,
    showSelectionCount,
    showStatistics,
    showSeparator: Boolean(summary) && showSize,
    showHeaderMeta: showStatistics || showSelectionCount,
  };
}
