// @vitest-environment jsdom
import { cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { renderWithTrpcEdge } from "~/components/feed/trpc-test-edge";

import ShopItemPage from "./page";

const session = vi.hoisted(() => ({
  user: { id: "user-owner" } as { id: string } | null,
}));

vi.mock("next/navigation", () => ({
  useParams: () => ({ slug: "barn-raising", productId: "product-print" }),
  usePathname: () => "/projects/barn-raising/shop/product-print",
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

const print = {
  id: "product-print",
  projectId: "project-barn",
  name: "Barn print",
  description: "A linocut of the frame going up.",
  price: 12.5,
  category: "FURNITURE",
  isActive: true,
};

function edge(product: () => unknown = () => print) {
  return {
    "project.getById": () => barn,
    "product.getById": product,
    "feed.publish": () => ({
      cardId: "card-1",
      outcome: "Created",
      subjectKind: "PRODUCT",
      subjectId: "product-print",
      audience: "PUBLIC",
    }),
  };
}

beforeEach(() => {
  session.user = { id: "user-owner" };
});
afterEach(cleanup);

describe("Shop item page", () => {
  it("shows the name, price as the feed formats it, category, description and availability", async () => {
    renderWithTrpcEdge(<ShopItemPage />, edge());

    await screen.findByRole("heading", { level: 1, name: "Barn print" });
    screen.getByText("$12.50");
    screen.getByText("Furniture");
    screen.getByText("A linocut of the frame going up.");
    screen.getByText("Available");
    expect(
      screen.getByRole("link", { name: /Barn raising/ }).getAttribute("href"),
    ).toBe("/projects/barn-raising");
  });

  it("writes a whole-dollar price without cents", async () => {
    renderWithTrpcEdge(
      <ShopItemPage />,
      edge(() => ({ ...print, price: 120 })),
    );
    await screen.findByText("$120");
  });

  it("the owner can share it to the feed", async () => {
    const { calls } = renderWithTrpcEdge(<ShopItemPage />, edge());

    fireEvent.click(
      await screen.findByRole("button", { name: "Share to feed" }),
    );
    fireEvent.click(screen.getByRole("button", { name: "Share" }));

    await waitFor(() =>
      expect(
        calls
          .filter((call) => call.path === "feed.publish")
          .map((call) => call.input),
      ).toEqual([{ subjectKind: "PRODUCT", subjectId: "product-print" }]),
    );
    await screen.findByText(/^Posted\. Visible to /);
  });

  it("a visitor sees the item but no Share to feed", async () => {
    session.user = { id: "user-visitor" };
    renderWithTrpcEdge(<ShopItemPage />, edge());
    await screen.findByRole("heading", { level: 1, name: "Barn print" });
    expect(screen.queryByRole("button", { name: "Share to feed" })).toBeNull();
  });

  it("an unlisted item is gone for a visitor and offered no share to its owner", async () => {
    session.user = { id: "user-visitor" };
    const view = renderWithTrpcEdge(
      <ShopItemPage />,
      edge(() => ({ ...print, isActive: false })),
    );
    await screen.findByRole("heading", { name: "This item isn't available" });
    expect(screen.queryByText("Barn print")).toBeNull();
    view.unmount();

    session.user = { id: "user-owner" };
    renderWithTrpcEdge(
      <ShopItemPage />,
      edge(() => ({ ...print, isActive: false })),
    );
    await screen.findByText("Not available");
    expect(screen.queryByRole("button", { name: "Share to feed" })).toBeNull();
  });

  it("an item that belongs to another project reads as missing", async () => {
    renderWithTrpcEdge(
      <ShopItemPage />,
      edge(() => ({ ...print, projectId: "project-elsewhere" })),
    );
    await screen.findByRole("heading", { name: "This item isn't available" });
    expect(screen.queryByText("Barn print")).toBeNull();
  });

  it("says it did not load, without the server's words, and recovers on retry", async () => {
    let attempts = 0;
    renderWithTrpcEdge(
      <ShopItemPage />,
      edge(() => {
        attempts += 1;
        if (attempts === 1) throw new Error("Product not found");
        return print;
      }),
    );
    const alert = await screen.findByRole("alert");
    expect(alert.textContent).not.toContain("Product not found");
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    await screen.findByRole("heading", { level: 1, name: "Barn print" });
  });
});
