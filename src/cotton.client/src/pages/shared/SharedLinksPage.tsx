import {
  Alert,
  Button,
  CircularProgress,
  Paper,
  Stack,
  Typography,
} from "@mui/material";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useConfirm } from "material-ui-confirm";
import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { useAuth } from "../../features/auth";
import { sharedLinksApi, type SharedLink } from "@shared/api/sharedLinksApi";
import { applyDisplayMetaToFile } from "@shared/crypto/displayMeta";
import { applyDisplayMetaToNode } from "@shared/crypto/folderDisplayMeta";
import { useDisplayProjection } from "@shared/crypto/useDisplayProjection";
import { usePageTitle } from "@shared/hooks/usePageTitle";
import { destructiveConfirmOptions } from "@shared/ui/confirmOptions";
import { SharedLinkList } from "./SharedLinkList";

const emptyLinks: SharedLink[] = [];
type SharedLinksSnapshot = Awaited<ReturnType<typeof sharedLinksApi.list>>;

function getServerTime(snapshot: SharedLinksSnapshot, clock: number) {
  return snapshot.serverTime + Math.max(0, clock - snapshot.receivedAt);
}

async function projectSharedLinks(links: SharedLink[]): Promise<SharedLink[]> {
  return Promise.all(
    links.map((link) => {
      switch (link.kind) {
        case "File":
          return applyDisplayMetaToFile(link);
        case "Folder":
          return applyDisplayMetaToNode(link);
      }
    }),
  );
}

export function SharedLinksPage() {
  const { t } = useTranslation(["sharedLinks", "routes", "common"]);
  const title = t("routes:shared");
  usePageTitle(title);
  const { user } = useAuth();
  const queryClient = useQueryClient();
  const confirm = useConfirm();
  const [showExpired, setShowExpired] = useState(false);
  const [clock, setClock] = useState(() => performance.now());
  const scope = ["sharedLinks", user?.id] as const;
  const query = useQuery({
    queryKey: [...scope, false],
    queryFn: ({ signal }) => sharedLinksApi.list(false, signal),
    enabled: Boolean(user),
    gcTime: 0,
  });
  const history = useQuery({
    queryKey: [...scope, true],
    queryFn: ({ signal }) => sharedLinksApi.list(true, signal),
    enabled: Boolean(user) && showExpired,
    gcTime: 0,
  });
  const snapshot = (showExpired ? history.data : undefined) ?? query.data;
  const now = snapshot ? getServerTime(snapshot, clock) : 0;
  const links = useDisplayProjection(
    snapshot?.links ?? emptyLinks,
    projectSharedLinks,
  );
  const activeLinks: SharedLink[] = [];
  const expiredLinks: SharedLink[] = [];
  let nextExpiry = Infinity;
  for (const link of links) {
    const expiry = link.expiresAt ? Date.parse(link.expiresAt) : Infinity;
    if (expiry <= now) {
      expiredLinks.push(link);
    } else {
      activeLinks.push(link);
      nextExpiry = Math.min(nextExpiry, expiry);
    }
  }

  useEffect(() => {
    const remaining = nextExpiry - now;
    const delay =
      remaining < 60_000 ? Math.max(1, Math.min(remaining, 1_000)) : 60_000;
    const timer = window.setTimeout(() => setClock(performance.now()), delay);
    return () => window.clearTimeout(timer);
  }, [nextExpiry, now]);

  const revoke = useMutation({
    mutationFn: sharedLinksApi.revoke,
    onSuccess: async (_, revoked) => {
      const revokedAt = performance.now();
      setClock(revokedAt);
      queryClient.setQueriesData<SharedLinksSnapshot>(
        { queryKey: scope },
        (current) => {
          if (!current) {
            return current;
          }
          const expiresAt = new Date(
            getServerTime(current, revokedAt),
          ).toISOString();
          return {
            ...current,
            links: current.links.map((link) =>
              link.kind === revoked.kind && link.id === revoked.id
                ? { ...link, expiresAt }
                : link,
            ),
          };
        },
      );
      await queryClient.invalidateQueries({ queryKey: scope });
    },
  });

  const confirmRevoke = async (link: SharedLink) => {
    const { confirmed } = await confirm({
      ...destructiveConfirmOptions,
      title: t("revokeTitle"),
      description: t("revokeConfirm", { name: link.name }),
      confirmationText: t("revoke"),
      cancellationText: t("common:actions.cancel"),
    });
    if (confirmed) {
      revoke.mutate({ id: link.id, kind: link.kind });
    }
  };

  return (
    <Paper
      sx={{
        width: "100%",
        maxWidth: 800,
        mx: "auto",
        mt: { xs: 1, md: 3 },
        mb: { xs: 2, md: 3 },
      }}
    >
      <Stack spacing={2} sx={{ p: { xs: 2, sm: 3 } }}>
        <Typography component="h1" variant="h5" sx={{ fontWeight: 700 }}>
          {title}
        </Typography>
        {query.isPending && <CircularProgress aria-label={title} size={24} />}
        {query.isError && (
          <Alert
            severity="error"
            action={
              <Button color="inherit" onClick={() => void query.refetch()}>
                {t("common:actions.retry")}
              </Button>
            }
          >
            {t("loadError")}
          </Alert>
        )}
        {revoke.isError && <Alert severity="error">{t("revokeError")}</Alert>}
        {query.isSuccess && activeLinks.length === 0 && (
          <Typography color="text.secondary">{t("empty")}</Typography>
        )}
        {activeLinks.length > 0 && (
          <SharedLinkList
            links={activeLinks}
            label={title}
            now={now}
            revokePending={revoke.isPending}
            onRevoke={(link) => void confirmRevoke(link)}
          />
        )}
        {query.data && (
          <Button
            size="small"
            color="inherit"
            aria-expanded={showExpired}
            onClick={() => setShowExpired((visible) => !visible)}
            sx={{ alignSelf: "flex-start" }}
          >
            {showExpired ? t("hideExpired") : t("showExpired")}
          </Button>
        )}
        {showExpired && history.isPending && (
          <CircularProgress aria-label={t("history")} size={20} />
        )}
        {showExpired && history.isError && (
          <Alert
            severity="error"
            action={
              <Button color="inherit" onClick={() => void history.refetch()}>
                {t("common:actions.retry")}
              </Button>
            }
          >
            {t("loadError")}
          </Alert>
        )}
        {showExpired && expiredLinks.length > 0 && (
          <SharedLinkList links={expiredLinks} label={t("history")} now={now} />
        )}
        {showExpired && history.isSuccess && expiredLinks.length === 0 && (
          <Typography color="text.secondary">{t("emptyHistory")}</Typography>
        )}
      </Stack>
    </Paper>
  );
}
