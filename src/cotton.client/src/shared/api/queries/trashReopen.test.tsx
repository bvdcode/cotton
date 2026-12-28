import { QueryClientProvider } from "@tanstack/react-query";
import { cleanup, renderHook, waitFor } from "@testing-library/react";
import type { PropsWithChildren } from "react";
import { afterEach, expect, it, vi } from "vitest";
import { createFile, createFolder } from "../../../test/fileFixtures";
import { nodesApi, type NodeResponse } from "../nodesApi";
import { queryClient } from "./queryClient";
import { useTrashChildrenQuery } from "./trash";

const wrapper = ({ children }: PropsWithChildren) => (
  <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
);

const response = (ids: string[]): NodeResponse => ({
  content: {
    node: createFolder(),
    ...createFolder(),
    nodes: [],
    files: ids.map((id) => createFile({ id })),
  },
  totalCount: ids.length,
});

const openTrash = () =>
  renderHook(() => useTrashChildrenQuery({ nodeId: "trash", isRoot: true }), {
    wrapper,
  });

afterEach(() => {
  cleanup();
  queryClient.clear();
  vi.restoreAllMocks();
});

it("lists a file deleted since the trash was last open", async () => {
  vi.spyOn(nodesApi, "getChildren")
    .mockResolvedValueOnce(response([]))
    .mockResolvedValueOnce(response(["deleted"]));
  const firstVisit = openTrash();
  await waitFor(() =>
    expect(firstVisit.result.current.data?.content.files).toEqual([]),
  );
  firstVisit.unmount();
  await new Promise((resolve) => setTimeout(resolve));

  const secondVisit = openTrash();
  await waitFor(() =>
    expect(
      secondVisit.result.current.data?.content.files.map((file) => file.id),
    ).toEqual(["deleted"]),
  );
});
