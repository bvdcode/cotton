import { MoreHoriz } from "@mui/icons-material";
import { IconButton, Tooltip } from "@mui/material";
import { useTranslation } from "react-i18next";
import { useShare } from "@shared/hooks/useShare";
import type { ShareLinkTarget } from "@shared/types/share";
import { getPressOrigin } from "@shared/utils/pressOrigin";

export const ShareOptionsButton = ({ target }: { target: ShareLinkTarget }) => {
  const { t } = useTranslation("files");
  const { openShareDialog } = useShare();
  return (
    <Tooltip title={t("share.options.title")}>
      <IconButton
        size="small"
        aria-label={t("share.options.title")}
        onClick={(event) => {
          event.stopPropagation();
          openShareDialog(target, getPressOrigin(event.currentTarget));
        }}
      >
        <MoreHoriz fontSize="small" />
      </IconButton>
    </Tooltip>
  );
};
