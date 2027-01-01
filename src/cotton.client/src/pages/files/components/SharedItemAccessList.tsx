import { Link as LinkIcon, Person } from "@mui/icons-material";
import {
  Link,
  List,
  ListItem,
  ListItemIcon,
  ListItemText,
  ListSubheader,
} from "@mui/material";
import { useTranslation } from "react-i18next";
import type { NodeUserShareDto } from "@shared/api/layoutsApi";
import type { SharedLink } from "@shared/api/sharedLinksApi";
import { formatTimeUntil } from "@shared/utils/formatTimeUntil";
import { getNodeSharePermissionKey } from "@shared/utils/nodeSharePermission";
import { shareLinks } from "@shared/utils/shareLinks";

interface SharedItemAccessListProps {
  links: SharedLink[];
  people: NodeUserShareDto[];
  now: number;
}

const getRightsKey = ({
  allowUpload,
  hideFolderContent,
}: SharedLink): string => {
  if (!allowUpload) {
    return "access.view";
  }
  return hideFolderContent ? "access.upload" : "access.viewAndUpload";
};

export const SharedItemAccessList = ({
  links,
  people,
  now,
}: SharedItemAccessListProps) => {
  const { t, i18n } = useTranslation(["sharedLinks", "files"]);
  const relativeFormatter = new Intl.RelativeTimeFormat(i18n.resolvedLanguage, {
    numeric: "auto",
  });

  const describeLink = (link: SharedLink): string =>
    [
      t(getRightsKey(link)),
      link.deleteAfterUse ? t("access.oneTime") : null,
      link.expiresAt
        ? t("expiresIn", {
            time: formatTimeUntil(
              relativeFormatter,
              Date.parse(link.expiresAt) - now,
            ),
          })
        : t("neverExpires"),
    ]
      .filter(Boolean)
      .join(" · ");

  return (
    <>
      {links.length > 0 && (
        <List
          dense
          subheader={
            <ListSubheader disableSticky>{t("access.links")}</ListSubheader>
          }
        >
          {links.map((link) => (
            <ListItem key={link.id}>
              <ListItemIcon sx={{ minWidth: 36 }}>
                <LinkIcon fontSize="small" />
              </ListItemIcon>
              <ListItemText
                primary={
                  <Link
                    href={shareLinks.buildShareUrl(link.token)}
                    target="_blank"
                    rel="noreferrer"
                    color="textPrimary"
                    noWrap
                    sx={{ display: "block" }}
                  >
                    {shareLinks.buildShareUrl(link.token, "")}
                  </Link>
                }
                secondary={describeLink(link)}
              />
            </ListItem>
          ))}
        </List>
      )}
      {people.length > 0 && (
        <List
          dense
          subheader={
            <ListSubheader disableSticky>
              {t("files:share.people.title")}
            </ListSubheader>
          }
        >
          {people.map((person) => (
            <ListItem key={person.id}>
              <ListItemIcon sx={{ minWidth: 36 }}>
                <Person fontSize="small" />
              </ListItemIcon>
              <ListItemText
                primary={person.username}
                secondary={t(getNodeSharePermissionKey(person.permission))}
                slotProps={{ primary: { noWrap: true } }}
              />
            </ListItem>
          ))}
        </List>
      )}
    </>
  );
};
