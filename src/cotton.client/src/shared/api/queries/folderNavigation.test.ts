import { QueryClient } from "@tanstack/react-query";
import { expect, it } from "vitest";
import { createFolder } from "../../../test/fileFixtures";
import type { NodeResponse } from "../nodesApi";
import { invalidateAllFolderListings } from "./folderRefresh";
import { findCachedChildFolder } from "./folderNavigation";
import { queryKeys } from "./queryKeys";

it("reuses a child folder only while its listing is current", async () => {
  const child = createFolder({ id: "child", parentId: "parent" });
  const page: NodeResponse = {
    content: {
      node: createFolder({ id: "parent" }),
      ...createFolder({ id: "parent" }),
      nodes: [child],
      files: [],
    },
    totalCount: 1,
  };
  for (const [queryKey, data] of [
    [queryKeys.nodeChildren.overview("parent", "user", 25_000), page],
    [
      queryKeys.nodeChildren.tiles("parent", "user"),
      { pages: [page], pageParams: [1] },
    ],
  ] as const) {
    const client = new QueryClient();
    client.setQueryData(queryKey, data);
    const find = () => findCachedChildFolder(client, "parent", "child", "user");
    expect(find()).toEqual(child);
    await invalidateAllFolderListings(client);
    expect(find()).toBeUndefined();
    client.clear();
  }
});
