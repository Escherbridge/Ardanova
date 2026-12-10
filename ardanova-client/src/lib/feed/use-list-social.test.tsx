// @vitest-environment jsdom
import { renderHook } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";

import { feedCardFixture } from "~/lib/feed/card-fixture";
import { socialPostFor } from "~/lib/feed/list-social-test-support";

const social = vi.hoisted(() => ({
  items: [] as unknown[],
  failing: false,
}));

vi.mock("next-auth/react", () => ({
  useSession: () => ({
    data: { user: { id: "member-1", name: "Mem" } },
    status: "authenticated",
  }),
}));
vi.mock("~/trpc/react", async () => ({
  api: (await import("~/lib/feed/list-social-test-support")).withListSocial(
    {},
    social,
  ),
}));

const { useListSocial } = await import("./use-list-social");

const row = feedCardFixture({
  id: "guild-1",
  subject: { kind: "GUILD", id: "guild-1" },
  project: null,
  guild: { id: "guild-1", name: "Forge", slug: "forge" },
});

describe("useListSocial", () => {
  it("gives a row with a post the post's id, counters and a Follow handler", () => {
    social.items = [socialPostFor("GUILD", "guild-1")];
    social.failing = false;
    const { result } = renderHook(() => useListSocial("GUILD", ["guild-1"]));

    const props = result.current.cardProps(row);
    expect(props.postBacked).toBe(true);
    expect(props.card.id).toBe("post-of-guild-1");
    expect(props.card.counters.likes).toBe(3);
    expect(props.viewerId).toBe("member-1");
    expect(props.onToggleFollow).toBeTypeOf("function");
  });

  it("degrades to a plain row, not a crash, when the social read fails", () => {
    social.items = [];
    social.failing = true;
    const { result } = renderHook(() => useListSocial("GUILD", ["guild-1"]));

    const props = result.current.cardProps(row);
    expect(props.postBacked).toBe(false);
    expect(props.card).toBe(row);
    expect(props.onToggleFollow).toBeUndefined();
    expect(props.viewerId).toBeUndefined();
  });
});
