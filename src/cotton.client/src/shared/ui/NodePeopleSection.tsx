import { PersonAdd, RemoveCircleOutlined } from "@mui/icons-material";
import {
  Alert,
  CircularProgress,
  IconButton,
  List,
  ListItem,
  Stack,
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import { useConfirm } from "material-ui-confirm";
import { useState } from "react";
import { useTranslation } from "react-i18next";
import { isAxiosError } from "@shared/api/httpClient";
import {
  useAddNodeShareMutation,
  useNodeSharesQuery,
  useRemoveNodeShareMutation,
} from "@shared/api/queries/nodeSharing";
import type { NodeUserShareDto } from "@shared/api/layoutsApi";
import { destructiveConfirmOptions } from "./confirmOptions";

interface NodePeopleSectionProps {
  nodeId: string;
}

export function NodePeopleSection({ nodeId }: NodePeopleSectionProps) {
  const { t } = useTranslation(["files", "common"]);
  const confirm = useConfirm();
  const [username, setUsername] = useState("");
  const [error, setError] = useState("");
  const shares = useNodeSharesQuery(nodeId, true);
  const addPerson = useAddNodeShareMutation(nodeId);
  const removePerson = useRemoveNodeShareMutation(nodeId);

  const getAddError = (failure: Error): string => {
    if (isAxiosError(failure) && failure.response?.status === 404) {
      return t("share.people.unknownUser");
    }
    return t("share.people.addError");
  };

  const add = () => {
    const value = username.trim();
    if (!value) {
      return;
    }
    setError("");
    addPerson.mutate(value, {
      onSuccess: () => setUsername(""),
      onError: (failure) => setError(getAddError(failure)),
    });
  };

  const remove = async (person: NodeUserShareDto): Promise<void> => {
    const result = await confirm({
      ...destructiveConfirmOptions,
      title: t("share.people.removeTitle"),
      description: t("share.people.removeConfirm", {
        username: person.username,
      }),
      confirmationText: t("share.people.removeAction"),
      cancellationText: t("common:actions.cancel"),
    });
    if (result.confirmed) {
      setError("");
      removePerson.mutate(person.userId, {
        onError: () => setError(t("share.people.removeError")),
      });
    }
  };

  return (
    <Stack spacing={1.5}>
      <Typography variant="subtitle1">{t("share.people.title")}</Typography>
      <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
        <TextField
          label={t("share.people.username")}
          value={username}
          disabled={addPerson.isPending}
          onChange={(event) => {
            setUsername(event.target.value);
            setError("");
          }}
          onKeyDown={(event) => {
            if (event.key === "Enter") {
              event.preventDefault();
              event.stopPropagation();
              add();
            }
          }}
          fullWidth
        />
        <Tooltip title={t("share.people.add")}>
          <span>
            <IconButton
              type="button"
              aria-label={t("share.people.add")}
              disabled={addPerson.isPending || username.trim().length === 0}
              onClick={add}
            >
              <PersonAdd />
            </IconButton>
          </span>
        </Tooltip>
      </Stack>
      {shares.isPending && (
        <CircularProgress size={20} aria-label={t("share.people.loading")} />
      )}
      {shares.isError && (
        <Alert severity="error">{t("share.people.loadError")}</Alert>
      )}
      {error && <Alert severity="error">{error}</Alert>}
      {shares.data && shares.data.length > 0 && (
        <List disablePadding>
          {shares.data.map((person) => (
            <ListItem key={person.id} disableGutters sx={{ gap: 1 }}>
              <Typography
                noWrap
                sx={{ flex: 1, minWidth: 0 }}
                title={person.username}
              >
                {person.username}
              </Typography>
              <Tooltip
                title={t("share.people.remove", { username: person.username })}
              >
                <span>
                  <IconButton
                    type="button"
                    aria-label={t("share.people.remove", {
                      username: person.username,
                    })}
                    disabled={removePerson.isPending}
                    onClick={() => void remove(person)}
                  >
                    <RemoveCircleOutlined />
                  </IconButton>
                </span>
              </Tooltip>
            </ListItem>
          ))}
        </List>
      )}
    </Stack>
  );
}
