import { DescriptionOutlined, FolderOutlined } from "@mui/icons-material";
import {
  Alert,
  Box,
  Button,
  CircularProgress,
  Link,
  List,
  ListItem,
  Paper,
  Stack,
  Typography,
} from "@mui/material";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useConfirm } from "material-ui-confirm";
import { useTranslation } from "react-i18next";
import { useAuth } from "../../features/auth";
import { sharedLinksApi, type SharedLink } from "@shared/api/sharedLinksApi";
import { applyDisplayMetaToFile } from "@shared/crypto/displayMeta";
import { applyDisplayMetaToNode } from "@shared/crypto/folderDisplayMeta";
import { useDisplayProjection } from "@shared/crypto/useDisplayProjection";
import { usePageTitle } from "@shared/hooks/usePageTitle";
import { destructiveConfirmOptions } from "@shared/ui/confirmOptions";
import { shareLinks } from "@shared/utils/shareLinks";

const emptyLinks: SharedLink[] = [];
const targetIcons = { File: DescriptionOutlined, Folder: FolderOutlined };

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
  const queryKey = ["sharedLinks", user?.id] as const;
  const query = useQuery({
    queryKey,
    queryFn: ({ signal }) => sharedLinksApi.list(signal),
    enabled: Boolean(user),
    gcTime: 0,
  });
  const links = useDisplayProjection(
    query.data ?? emptyLinks,
    projectSharedLinks,
  );
  const revoke = useMutation({
    mutationFn: sharedLinksApi.revoke,
    onSuccess: async (_, revoked) => {
      queryClient.setQueryData<SharedLink[]>(queryKey, (current) =>
        current?.filter(
          (link) => link.kind !== revoked.kind || link.id !== revoked.id,
        ),
      );
      await queryClient.invalidateQueries({ queryKey });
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
        {query.isSuccess && links.length === 0 && (
          <Typography color="text.secondary">{t("empty")}</Typography>
        )}
        {links.length > 0 && (
          <List disablePadding aria-label={title}>
            {links.map((link, index) => {
              const TargetIcon = targetIcons[link.kind];
              const url = shareLinks.buildShareUrl(link.token);
              return (
                <ListItem
                  key={`${link.kind}:${link.id}`}
                  disableGutters
                  divider={index < links.length - 1}
                  sx={{ gap: { xs: 1, sm: 2 }, py: 1.5 }}
                >
                  <TargetIcon color="action" />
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
                      {shareLinks.buildShareUrl(link.token, "")}
                    </Link>
                  </Box>
                  <Button
                    color="error"
                    size="small"
                    disabled={revoke.isPending}
                    onClick={() => void confirmRevoke(link)}
                    sx={(theme) => ({
                      flexShrink: 0,
                      color: theme.palette.error.light,
                      ...theme.applyStyles("light", {
                        color: theme.palette.error.dark,
                      }),
                    })}
                  >
                    {t("revoke")}
                  </Button>
                </ListItem>
              );
            })}
          </List>
        )}
      </Stack>
    </Paper>
  );
}
