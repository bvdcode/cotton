import { fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { AuthPhase } from "./types";
import { RequireAuth } from "./RequireAuth";
import { readStringProperty } from "../../shared/utils/typeGuards";

const testState = vi.hoisted(() => ({
  phase: "booting" as AuthPhase,
  restoreSession: vi.fn<() => Promise<void>>(),
}));

vi.mock("./useAuth", () => ({
  useAuth: () => ({
    phase: testState.phase,
    restoreSession: testState.restoreSession,
  }),
}));

const LoginLocation = () => {
  const location = useLocation();
  const from = readStringProperty(location.state, "from");
  return <div>login page {from}</div>;
};

const renderGuard = (
  initialEntry:
    string | { pathname: string; state: { from: string } } = "/private",
) =>
  render(
    <MemoryRouter initialEntries={[initialEntry]}>
      <Routes>
        <Route
          path="*"
          element={
            <RequireAuth>
              <div>private content</div>
            </RequireAuth>
          }
        />
        <Route path="/login" element={<LoginLocation />} />
      </Routes>
    </MemoryRouter>,
  );

describe("RequireAuth", () => {
  beforeEach(() => {
    testState.phase = "booting";
    testState.restoreSession.mockReset();
    testState.restoreSession.mockResolvedValue();
  });

  it("renders nothing while the single app bootstrap is pending", () => {
    const { container } = renderGuard();

    expect(container).toBeEmptyDOMElement();
  });

  it("redirects anonymous users to login", () => {
    testState.phase = "anonymous";

    renderGuard();

    expect(screen.getByText("login page /private")).toBeInTheDocument();
  });

  it("preserves the query when redirecting to login", () => {
    testState.phase = "anonymous";

    renderGuard("/private?returnTo=mobile");

    expect(
      screen.getByText("login page /private?returnTo=mobile"),
    ).toBeInTheDocument();
  });

  it("keeps the original approval URL when signing out during factor setup", () => {
    testState.phase = "anonymous";
    const from = "/oauth/app-code/123?returnTo=mobile";

    renderGuard({ pathname: "/settings/factors", state: { from } });

    expect(screen.getByText(`login page ${from}`)).toBeInTheDocument();
  });

  it("returns home after signing out from a direct factor setup visit", () => {
    testState.phase = "anonymous";
    renderGuard("/settings/factors");

    expect(screen.getByText("login page /")).toBeInTheDocument();
  });

  it("renders protected content for authenticated users", () => {
    testState.phase = "authenticated";

    renderGuard();

    expect(screen.getByText("private content")).toBeInTheDocument();
  });

  it("keeps the route in place and offers retry while unavailable", () => {
    testState.phase = "unavailable";

    renderGuard();
    fireEvent.click(screen.getByRole("button", { name: "actions.retry" }));

    expect(screen.queryByText(/login page/)).not.toBeInTheDocument();
    expect(testState.restoreSession).toHaveBeenCalledTimes(1);
  });
});
