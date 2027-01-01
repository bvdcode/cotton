import { isJsonObject, type JsonValue } from "../types/json";
import { isGuidString } from "../utils/guid";
import { HUB_METHODS, type HubMethod } from "./hubMethods";

export const getAffectedNodeIds = (
  method: HubMethod,
  args: JsonValue[],
): Set<string> => {
  const payload = args[0];
  const affected = new Set<string>();

  if (!isJsonObject(payload)) {
    return affected;
  }

  const addGuid = (value: JsonValue | undefined): void => {
    if (typeof value === "string" && isGuidString(value)) {
      affected.add(value);
    }
  };

  const addPayloadGuid = (key: string): void => addGuid(payload[key]);

  const addNestedGuid = (objectKey: string, nestedKey: string): void => {
    const nested = payload[objectKey];
    if (!isJsonObject(nested)) {
      return;
    }

    addGuid(nested[nestedKey]);
  };

  switch (method) {
    case HUB_METHODS.FileCreated:
    case HUB_METHODS.FileUpdated:
    case HUB_METHODS.FileRenamed:
    case HUB_METHODS.FileRestored:
      addPayloadGuid("nodeId");
      break;

    case HUB_METHODS.FileDeleted:
      addPayloadGuid("parentNodeId");
      break;

    case HUB_METHODS.FileMoved:
      addPayloadGuid("oldParentId");
      addPayloadGuid("newParentId");
      addNestedGuid("file", "nodeId");
      break;

    case HUB_METHODS.NodeCreated:
    case HUB_METHODS.NodeMetadataUpdated:
    case HUB_METHODS.NodeRenamed:
    case HUB_METHODS.NodeRestored:
      addPayloadGuid("id");
      addPayloadGuid("parentId");
      break;

    case HUB_METHODS.NodeDeleted:
      addPayloadGuid("nodeId");
      addPayloadGuid("parentNodeId");
      break;

    case HUB_METHODS.NodeMoved:
      addPayloadGuid("oldParentId");
      addPayloadGuid("newParentId");
      addNestedGuid("node", "id");
      addNestedGuid("node", "parentId");
      break;

    case HUB_METHODS.FolderContentsChanged:
      if (Array.isArray(payload.nodeIds)) {
        payload.nodeIds.forEach(addGuid);
      }
      break;
  }

  return affected;
};
