import { PeopleAlt } from "@mui/icons-material";
import { Box, IconButton, Popover, Tooltip } from "@mui/material";
import { useQuery } from "@tanstack/react-query";
import { useState, type SyntheticEvent } from "react";
import { useTranslation } from "react-i18next";
import { useGrantedNodeSharesQuery } from "@shared/api/queries/nodeSharing";
import {
  getSharedLinksServerTime,
  sharedLinksQueryOptions,
} from "@shared/api/queries/sharedLinks";
import { useAuthStore } from "@shared/store/authStore";
import { SharedItemAccessList } from "./SharedItemAccessList";

interface SharedItemBadgeProps {
  itemId: string;
  name: string;
}

interface OpenedBadge {
  anchor: HTMLElement;
  clock: number;
}

const stopPropagation = (event: SyntheticEvent) => event.stopPropagation();

export const SharedItemBadge = ({ itemId, name }: SharedItemBadgeProps) => {
  const { t } = useTranslation("sharedLinks");
  const [opened, setOpened] = useState<OpenedBadge | null>(null);
  const userId = useAuthStore((state) => state.user?.id ?? "");
  const { data: links } = useQuery({
    ...sharedLinksQueryOptions(userId, false),
    enabled: userId.length > 0,
    select: (snapshot) => ({
      ...snapshot,
      links: snapshot.links.filter((link) => link.targetId === itemId),
    }),
  });
  const { data: people } = useGrantedNodeSharesQuery(itemId);
  const label = t("access.label", { name });

  if (!links?.links.length && !people?.length) {
    return null;
  }

  return (
    <Box
      component="span"
      onClick={stopPropagation}
      onKeyDown={stopPropagation}
      onPointerDown={stopPropagation}
      sx={{ display: "inline-flex", flexShrink: 0 }}
    >
      <Tooltip title={label}>
        <IconButton
          size="small"
          aria-label={label}
          aria-haspopup="dialog"
          onClick={(event) =>
            setOpened({
              anchor: event.currentTarget,
              clock: performance.now(),
            })
          }
          sx={{
            p: 0.5,
            color: "text.primary",
            bgcolor: "background.paper",
            "&:hover": { bgcolor: "background.paper" },
          }}
        >
          <PeopleAlt sx={{ fontSize: 16 }} />
        </IconButton>
      </Tooltip>
      <Popover
        open={opened !== null}
        anchorEl={opened?.anchor}
        onClose={() => setOpened(null)}
        anchorOrigin={{ vertical: "bottom", horizontal: "right" }}
        transformOrigin={{ vertical: "top", horizontal: "right" }}
        slotProps={{
          paper: {
            role: "dialog",
            "aria-label": label,
            sx: { width: 320, maxWidth: "calc(100% - 32px)", maxHeight: 420 },
          },
        }}
      >
        {opened && (
          <SharedItemAccessList
            links={links?.links ?? []}
            people={people ?? []}
            now={links ? getSharedLinksServerTime(links, opened.clock) : 0}
          />
        )}
      </Popover>
    </Box>
  );
};
