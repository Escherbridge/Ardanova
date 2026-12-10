// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import AdminDisputesPage from "./page";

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
        useQuery: () => ({
          data: [],
          isLoading: false,
          error: null,
        }),
      },
    },
  },
}));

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
});
