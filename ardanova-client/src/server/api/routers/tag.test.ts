import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));

const { findMany } = vi.hoisted(() => ({ findMany: vi.fn() }));
vi.mock("~/server/auth", () => ({ auth: async () => null }));
vi.mock("~/server/db", () => ({ db: { tag: { findMany } } }));

import { createCallerFactory, createTRPCContext } from "~/server/api/trpc";
import { tagRouter } from "./tag";

const caller = async () =>
  createCallerFactory(tagRouter)(
    await createTRPCContext({ headers: new Headers() }),
  );

const row = (overrides: Record<string, unknown>) => ({
  slug: "x",
  label: "X",
  kind: "TOPIC",
  description: null,
  colorToken: null,
  sectorCode: null,
  parent: null,
  ...overrides,
});

describe("tag.resolve", () => {
  beforeEach(() => findMany.mockReset());

  it("names the industry of an industry tag, of a topic under one, and of neither", async () => {
    findMany.mockResolvedValue([
      row({
        slug: "agriculture-food",
        label: "Agriculture and food systems",
        kind: "INDUSTRY",
        sectorCode: "AGRICULTURE",
      }),
      row({
        slug: "plant-data",
        label: "Plant data",
        parent: {
          slug: "agriculture-food",
          label: "Agriculture and food systems",
          kind: "INDUSTRY",
        },
      }),
      row({ slug: "pilot-demo", label: "Pilot demo data" }),
      row({ slug: "gis", label: "GIS", kind: "SKILL" }),
    ]);

    const tags = await (
      await caller()
    ).resolve({
      slugs: [
        "agriculture-food",
        "plant-data",
        "pilot-demo",
        "gis",
        "my-own-tag",
      ],
    });

    expect(
      Object.fromEntries(
        tags.map((tag) => [tag.slug, tag.industry?.slug ?? null]),
      ),
    ).toEqual({
      "agriculture-food": "agriculture-food",
      "plant-data": "agriculture-food",
      "pilot-demo": null,
      gis: null,
    });
    // An unknown hashtag is simply absent from the answer; asking never fails because a tag has no row.
    expect(tags.map((tag) => tag.slug)).not.toContain("my-own-tag");
    const [query] = findMany.mock.calls[0] as [{ where: unknown }];
    expect(query.where).toMatchObject({
      slug: {
        in: [
          "agriculture-food",
          "plant-data",
          "pilot-demo",
          "gis",
          "my-own-tag",
        ],
      },
      isActive: true,
    });
  });

  it("refuses an oversized or malformed slug list before it reaches the database", async () => {
    const api = await caller();
    await expect(
      api.resolve({
        slugs: Array.from({ length: 51 }, (_, index) => `tag-${index}`),
      }),
    ).rejects.toThrow();
    await expect(api.resolve({ slugs: ["x"] })).rejects.toThrow();
    expect(findMany).not.toHaveBeenCalled();
  });
});
