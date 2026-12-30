import { fireEvent, render, screen } from "@testing-library/react";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { expect, it, vi } from "vitest";
import { act } from "react";
import { SharedLinksPage } from "./SharedLinksPage";

vi.mock("react-i18next", () => ({
  useTranslation: () => ({ t: (key: string) => key }),
}));
vi.mock("./SharedLinksContent", () => ({
  SharedLinksContent: () => <p>links content</p>,
}));
vi.mock("./SharedWithMeContent", () => ({
  SharedWithMeContent: () => <p>received content</p>,
}));

it("keeps the selected tab in the address and restores it on back", async () => {
  const router = createMemoryRouter(
    [{ path: "/shared", element: <SharedLinksPage /> }],
    { initialEntries: ["/shared"] },
  );
  render(<RouterProvider router={router} />);
  expect(screen.getByText("links content")).toBeInTheDocument();

  fireEvent.click(screen.getByRole("tab", { name: "tabs.sharedWithMe" }));
  expect(await screen.findByText("received content")).toBeInTheDocument();
  expect(router.state.location.search).toBe("?tab=shared-with-me");

  await act(() => router.navigate(-1));
  expect(screen.getByText("links content")).toBeInTheDocument();
});
