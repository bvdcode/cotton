import { DescriptionOutlined, FolderOutlined } from "@mui/icons-material";
import {
  Box,
  Button,
  Link,
  List,
  ListItem,
  Stack,
  Typography,
  type Theme,
} from "@mui/material";
import { useTranslation } from "react-i18next";
import type { SharedLink } from "@shared/api/sharedLinksApi";
import { shareLinks } from "@shared/utils/shareLinks";

const targetIcons = { File: DescriptionOutlined, Folder: FolderOutlined };
const minuteMs = 60_000;
const hourMs = 60 * minuteMs;
const dayMs = 24 * hourMs;
const units = [
  { unit: "year", ms: 365 * dayMs },
  { unit: "month", ms: 30 * dayMs },
  { unit: "day", ms: dayMs },
  { unit: "hour", ms: hourMs },
  { unit: "minute", ms: minuteMs },
] as const;

function formatTimeUntil(format: Intl.RelativeTimeFormat, difference: number) {
  const distance = Math.abs(difference);
  const { unit, ms } = units.find((unit) => distance >= unit.ms) ?? {
    unit: "second",
    ms: 1_000,
  };
  const count = Math.floor(distance / ms);
  return format.format(difference > 0 ? Math.max(1, count) : -count, unit);
}

const errorText = (theme: Theme) => ({
  color: theme.palette.error.light,
  ...theme.applyStyles("light", { color: theme.palette.error.dark }),
});

interface SharedLinkListProps {
  links: SharedLink[];
  label: string;
  now: number;
  revokePending?: boolean;
  onRevoke?: (link: SharedLink) => void;
}

export function SharedLinkList({
  links,
  label,
  now,
  revokePending,
  onRevoke,
}: SharedLinkListProps) {
  const { t, i18n } = useTranslation(["sharedLinks", "common"]);
  const locale = i18n.resolvedLanguage;
  const relativeFormatter = new Intl.RelativeTimeFormat(locale, {
    numeric: "auto",
  });
  const dateFormatter = new Intl.DateTimeFormat(locale, {
    dateStyle: "long",
    timeStyle: "short",
  });
  const expired = onRevoke === undefined;

  return (
    <List disablePadding aria-label={label}>
      {links.map((link, index) => {
        const TargetIcon = targetIcons[link.kind];
        const path = shareLinks.buildShareUrl(link.token, "");
        const url = shareLinks.buildShareUrl(link.token);
        const expiration = link.expiresAt ? Date.parse(link.expiresAt) : null;
        const status =
          expiration === null
            ? t("neverExpires")
            : t(expired ? "expiredAgo" : "expiresIn", {
                time:
                  expired && now - expiration < 10_000
                    ? t("common:time.justNow")
                    : formatTimeUntil(relativeFormatter, expiration - now),
              });

        return (
          <ListItem
            key={`${link.kind}:${link.id}`}
            disableGutters
            divider={index < links.length - 1}
            sx={{ gap: { xs: 1, sm: 2 }, py: 1.5 }}
          >
            <TargetIcon color="action" />
            <Stack
              direction={{ xs: "column", sm: "row" }}
              spacing={{ xs: 0.5, sm: 2 }}
              sx={{
                flex: 1,
                minWidth: 0,
                alignItems: { sm: "center" },
              }}
            >
              <Box sx={{ flex: 1, minWidth: 0 }}>
                <Typography
                  title={link.name}
                  sx={{
                    display: "-webkit-box",
                    WebkitBoxOrient: "vertical",
                    WebkitLineClamp: 2,
                    overflow: "hidden",
                    overflowWrap: "anywhere",
                  }}
                >
                  {link.name}
                </Typography>
                {expired ? (
                  <Typography
                    variant="body2"
                    noWrap
                    title={path}
                    color="text.secondary"
                  >
                    {path}
                  </Typography>
                ) : (
                  <Link
                    href={url}
                    target="_blank"
                    rel="noreferrer"
                    variant="body2"
                    title={url}
                    noWrap
                    sx={(theme) => ({
                      display: "block",
                      ...theme.applyStyles("light", {
                        color: theme.palette.text.primary,
                      }),
                    })}
                  >
                    {path}
                  </Link>
                )}
              </Box>
              <Typography
                component="span"
                title={
                  expiration === null
                    ? undefined
                    : dateFormatter.format(expiration)
                }
                variant="body2"
                color="text.secondary"
                sx={(theme) => ({
                  maxWidth: { sm: "45%" },
                  textAlign: { sm: "right" },
                  ...(expired && errorText(theme)),
                })}
              >
                {status}
              </Typography>
            </Stack>
            {onRevoke && (
              <Button
                color="error"
                size="small"
                disabled={revokePending}
                onClick={() => onRevoke(link)}
                sx={(theme) => ({ flexShrink: 0, ...errorText(theme) })}
              >
                {t("revoke")}
              </Button>
            )}
          </ListItem>
        );
      })}
    </List>
  );
}
