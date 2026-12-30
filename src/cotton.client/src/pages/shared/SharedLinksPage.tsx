import { Paper, Stack, Tab, Tabs, Typography } from "@mui/material";
import { useTranslation } from "react-i18next";
import { useSearchParams } from "react-router-dom";
import { usePageTitle } from "@shared/hooks/usePageTitle";
import { SharedLinksContent } from "./SharedLinksContent";
import { SharedWithMeContent } from "./SharedWithMeContent";

type SharedTab = "links" | "shared-with-me";

const getTab = (value: string | null): SharedTab =>
  value === "shared-with-me" ? "shared-with-me" : "links";

export function SharedLinksPage() {
  const { t } = useTranslation(["sharedLinks", "routes"]);
  const [searchParams, setSearchParams] = useSearchParams();
  const tab = getTab(searchParams.get("tab"));
  const title = t("routes:shared");
  usePageTitle(title);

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
        <Tabs
          value={tab}
          onChange={(_, value: SharedTab) => setSearchParams({ tab: value })}
          aria-label={title}
          sx={{ "& .MuiTab-root.Mui-selected": { color: "text.primary" } }}
        >
          <Tab value="links" label={t("tabs.links")} />
          <Tab value="shared-with-me" label={t("tabs.sharedWithMe")} />
        </Tabs>
        {tab === "links" ? <SharedLinksContent /> : <SharedWithMeContent />}
      </Stack>
    </Paper>
  );
}
