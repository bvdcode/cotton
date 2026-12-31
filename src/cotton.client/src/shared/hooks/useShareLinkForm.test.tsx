import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { act, renderHook, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { beforeEach, expect, it, vi } from "vitest";
import { filesApi } from "@shared/api/filesApi";
import { useShareLinkForm } from "./useShareLinkForm";

vi.mock("@shared/api/filesApi", () => ({
  filesApi: { getShareLink: vi.fn() },
}));

const target = { kind: "file", id: "file-1", name: "Photo.jpg" } as const;

const renderForm = () => {
  const client = new QueryClient();
  return renderHook(() => useShareLinkForm(target), {
    wrapper: ({ children }: { children: ReactNode }) => (
      <QueryClientProvider client={client}>{children}</QueryClientProvider>
    ),
  }).result;
};

beforeEach(() => {
  vi.mocked(filesApi.getShareLink).mockReset();
});

it("replaces the active link, also after a failed attempt", async () => {
  vi.mocked(filesApi.getShareLink)
    .mockResolvedValueOnce("/s/first")
    .mockRejectedValueOnce(new Error("offline"))
    .mockResolvedValueOnce("/s/second")
    .mockResolvedValueOnce("/s/second");
  const form = renderForm();
  await waitFor(() => expect(form.current.link).toContain("/s/first"));

  act(() => form.current.setName("taken"));
  act(() => form.current.createLink());
  await waitFor(() => expect(form.current.error).not.toBe(""));

  act(() => form.current.setName("second"));
  act(() => form.current.createLink());
  await waitFor(() => expect(form.current.link).toContain("/s/second"));

  act(() => form.current.setUnit("weeks"));
  act(() => form.current.createLink());
  await waitFor(() => expect(form.current.link).toContain("/s/second"));

  expect(
    vi
      .mocked(filesApi.getShareLink)
      .mock.calls.map(([, , name, replaced]) => [name, replaced]),
  ).toEqual([
    ["", undefined],
    ["taken", "first"],
    ["second", "first"],
    ["second", "second"],
  ]);
});

it("lets a failed first link be requested again", async () => {
  vi.mocked(filesApi.getShareLink)
    .mockRejectedValueOnce(new Error("offline"))
    .mockResolvedValueOnce("/s/first");
  const form = renderForm();
  await waitFor(() => expect(form.current.error).not.toBe(""));
  expect(form.current.needsCreation).toBe(true);

  act(() => form.current.createLink());
  await waitFor(() => expect(form.current.link).toContain("/s/first"));
  expect(form.current.error).toBe("");
});

it("does not request another link while one is being created", async () => {
  let finish: (url: string) => void = () => undefined;
  vi.mocked(filesApi.getShareLink).mockReturnValueOnce(
    new Promise<string>((resolve) => {
      finish = resolve;
    }),
  );
  const form = renderForm();
  expect(form.current.pending).toBe(true);

  act(() => form.current.setName("second"));
  act(() => form.current.createLink());
  expect(filesApi.getShareLink).toHaveBeenCalledTimes(1);

  act(() => finish("/s/first"));
  await waitFor(() => expect(form.current.pending).toBe(false));
});
