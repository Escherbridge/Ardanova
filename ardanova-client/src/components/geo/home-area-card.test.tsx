// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import { HomeAreaCard } from "./home-area-card";

vi.mock("~/trpc/react", () => ({
  api: {
    useUtils: () => ({
      place: {
        myArea: { invalidate: () => Promise.resolve() },
      },
    }),
    place: {
      myArea: {
        useQuery: () => ({
          data: null,
          isLoading: false,
          error: null,
        }),
      },
      setMyArea: {
        useMutation: () => ({
          mutate: vi.fn(),
          isPending: false,
        }),
      },
      search: {
        useQuery: () => ({
          data: undefined,
          isLoading: false,
          error: null,
        }),
      },
    },
  },
}));

afterEach(cleanup);

describe("HomeAreaCard", () => {
  it("wraps action buttons so they do not overflow 375px viewports", () => {
    render(<HomeAreaCard />);
    const saveButton = screen.getByRole("button", {
      name: "Save travel distance",
    });
    expect(saveButton.parentElement?.className).toContain("flex-wrap");
  });
});
