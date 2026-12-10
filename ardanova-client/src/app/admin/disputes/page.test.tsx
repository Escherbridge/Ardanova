// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import AdminDisputesPage from "./page";

const queryState = vi.hoisted(() => ({
  data: [] as unknown[] | undefined,
  isLoading: false,
  error: null as Error | null,
}));

vi.mock("next-auth/react", () => ({
  useSession: () => ({
    data: { user: { id: "admin-1", role: "ADMIN" } },
    status: "authenticated",
  }),
}));

vi.mock("~/trpc/react", () => ({
  api: {
    useUtils: () => ({
      taskEscrow: {
        listDisputed: { invalidate: () => Promise.resolve() },
      },
    }),
    taskEscrow: {
      listDisputed: {
        useQuery: () => queryState,
      },
    },
  },
}));

beforeEach(() => {
  queryState.data = [];
  queryState.isLoading = false;
  queryState.error = null;
});
afterEach(cleanup);

describe("AdminDisputesPage", () => {
  it("renders scope callout and empty state with full-contrast semantic classes", () => {
    const { container } = render(<AdminDisputesPage />);

    const scopeCallout = screen
      .getByText("What this page can decide:")
      .closest("div");
    expect(scopeCallout?.className).toContain("text-system");
    expect(scopeCallout?.className).not.toContain("text-neon-cyan/80");

    const emptySubtext = screen.getByText("All escrows are in good standing.");
    expect(emptySubtext.className).toContain("text-muted-foreground");
    expect(emptySubtext.className).not.toContain("text-muted-foreground/60");
    expect(container.innerHTML).not.toContain("border-white/");
  });

  it("renders plain query-error copy and never leaks raw error.message", () => {
    queryState.data = undefined;
    queryState.error = new Error("prisma socket ECONNRESET 10.0.0.4");
    render(<AdminDisputesPage />);

    expect(screen.getByText("Failed to load disputes")).toBeTruthy();
    expect(document.body.textContent).not.toContain("prisma socket");
    expect(document.body.textContent).not.toContain("ECONNRESET");
    expect(document.body.textContent).toContain("connection or service error");
  });
});
