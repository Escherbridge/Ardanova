// @vitest-environment jsdom
import { cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { TRPCClientError } from "@trpc/client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { renderWithTrpcEdge } from "~/components/feed/trpc-test-edge";

import NewShopItemPage from "./page";

const push = vi.fn();
const session = vi.hoisted(() => ({
  user: { id: "user-owner" } as { id: string } | null,
}));

vi.mock("next/navigation", () => ({
  useParams: () => ({ slug: "barn-raising" }),
  useRouter: () => ({ push, replace: push, prefetch: () => undefined }),
  usePathname: () => "/projects/barn-raising/shop/new",
}));
vi.mock("next-auth/react", () => ({
  useSession: () => ({
    status: session.user ? "authenticated" : "unauthenticated",
    data: session.user ? { user: session.user } : null,
  }),
}));

const barn = {
  id: "project-barn",
  title: "Barn raising",
  slug: "barn-raising",
  createdById: "user-owner",
};

const created = { id: "product-print", projectId: "project-barn" };

const edge = (overrides: Record<string, () => unknown> = {}) => ({
  "project.getById": () => barn,
  "product.create": () => created,
  "feed.publish": () => ({
    cardId: "card-1",
    outcome: "Created",
    subjectKind: "PRODUCT",
    subjectId: "product-print",
    audience: "PUBLIC",
  }),
  ...overrides,
});

const callsTo = (calls: { path: string; input: unknown }[], path: string) =>
  calls.filter((call) => call.path === path).map((call) => call.input);

// Radix measures the checkbox with a ResizeObserver, which jsdom lacks.
beforeEach(() => {
  session.user = { id: "user-owner" };
  vi.stubGlobal(
    "ResizeObserver",
    class {
      observe = vi.fn();
      unobserve = vi.fn();
      disconnect = vi.fn();
    },
  );
});
afterEach(() => {
  cleanup();
  push.mockReset();
  vi.unstubAllGlobals();
});

function fillIn({ name = "Barn print", price = "12.5" } = {}) {
  fireEvent.change(screen.getByLabelText("Name"), { target: { value: name } });
  fireEvent.change(screen.getByLabelText("Price"), {
    target: { value: price },
  });
}

describe("Add a shop item", () => {
  it("creates the item, posts it to the feed by default and lands on its page", async () => {
    const { calls } = renderWithTrpcEdge(<NewShopItemPage />, edge());
    await screen.findByRole("heading", { level: 1, name: "Add a shop item" });
    expect(
      screen
        .getByRole("checkbox", { name: "Post to the feed" })
        .getAttribute("aria-checked"),
    ).toBe("true");

    fillIn();
    fireEvent.change(screen.getByLabelText("Category"), {
      target: { value: "Furniture" },
    });
    fireEvent.change(screen.getByLabelText("Description"), {
      target: { value: "A linocut." },
    });
    fireEvent.click(screen.getByRole("button", { name: "Add item" }));

    await waitFor(() =>
      expect(push).toHaveBeenCalledWith(
        "/projects/barn-raising/shop/product-print",
      ),
    );
    expect(callsTo(calls, "product.create")).toEqual([
      {
        projectId: "project-barn",
        name: "Barn print",
        price: 12.5,
        category: "Furniture",
        description: "A linocut.",
      },
    ]);
    expect(callsTo(calls, "feed.publish")).toEqual([
      { subjectKind: "PRODUCT", subjectId: "product-print" },
    ]);
  });

  it("unticked, creates the item and leaves the feed alone", async () => {
    const { calls } = renderWithTrpcEdge(<NewShopItemPage />, edge());
    await screen.findByRole("heading", { level: 1, name: "Add a shop item" });
    fireEvent.click(screen.getByRole("checkbox", { name: "Post to the feed" }));
    fillIn({ price: "0" });
    fireEvent.click(screen.getByRole("button", { name: "Add item" }));

    await waitFor(() => expect(push).toHaveBeenCalled());
    expect(callsTo(calls, "feed.publish")).toEqual([]);
    expect(callsTo(calls, "product.create")).toEqual([
      { projectId: "project-barn", name: "Barn print", price: 0 },
    ]);
  });

  it("will not submit without a name and a price that is a number of at least zero", async () => {
    renderWithTrpcEdge(<NewShopItemPage />, edge());
    await screen.findByRole("heading", { level: 1, name: "Add a shop item" });
    const submit = screen.getByRole<HTMLButtonElement>("button", {
      name: "Add item",
    });
    expect(submit.disabled).toBe(true);
    fillIn({ name: "Barn print", price: "" });
    expect(submit.disabled).toBe(true);
    fillIn({ name: "Barn print", price: "-3" });
    expect(submit.disabled).toBe(true);
    fillIn({ name: "  ", price: "5" });
    expect(submit.disabled).toBe(true);
    fillIn({ name: "Barn print", price: "5" });
    expect(submit.disabled).toBe(false);
  });

  it("a failed create stays on the form, in plain words, with nothing posted", async () => {
    const { calls } = renderWithTrpcEdge(
      <NewShopItemPage />,
      edge({
        "product.create": () => {
          throw new TRPCClientError("Access denied");
        },
      }),
    );
    await screen.findByRole("heading", { level: 1, name: "Add a shop item" });
    fillIn();
    fireEvent.click(screen.getByRole("button", { name: "Add item" }));

    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toMatch(/^We couldn't add the shop item/);
    expect(alert.textContent).not.toContain("Access denied");
    expect(push).not.toHaveBeenCalled();
    expect(callsTo(calls, "feed.publish")).toEqual([]);
  });

  it("a failed post keeps the new item, says so, and Continue leaves without it", async () => {
    renderWithTrpcEdge(
      <NewShopItemPage />,
      edge({
        "feed.publish": () => {
          throw new TRPCClientError("down");
        },
      }),
    );
    await screen.findByRole("heading", { level: 1, name: "Add a shop item" });
    fillIn();
    fireEvent.click(screen.getByRole("button", { name: "Add item" }));

    const notice = await screen.findByRole("alert");
    expect(notice.textContent).toContain(
      "Created. It could not be posted to the feed.",
    );
    expect(push).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole("button", { name: "Continue" }));
    expect(push).toHaveBeenCalledWith(
      "/projects/barn-raising/shop/product-print",
    );
  });

  it("only the owner gets the form", async () => {
    session.user = { id: "user-visitor" };
    renderWithTrpcEdge(<NewShopItemPage />, edge());
    await screen.findByRole("heading", {
      level: 1,
      name: "Only the project owner can add shop items",
    });
    expect(screen.queryByLabelText("Name")).toBeNull();
  });
});
