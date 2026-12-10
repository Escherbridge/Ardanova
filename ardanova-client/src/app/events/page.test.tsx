// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import EventsPage from "./page";
import { socialPostFor } from "~/lib/feed/list-social-test-support";

const social = vi.hoisted(() => ({
  items: [] as unknown[],
  failing: false,
}));
const state = vi.hoisted(() => ({
  events: {} as Record<string, unknown>,
}));

vi.mock("next/navigation", () => ({ usePathname: () => "/events" }));
vi.mock("next-auth/react", () => ({
  useSession: () => ({
    data: { user: { id: "member-1" } },
    status: "authenticated",
  }),
}));
// Network edge: the tRPC hooks. The page's own search, filter and list logic runs for real.
vi.mock("~/trpc/react", async () => {
  const { withListSocial } = await import(
    "~/lib/feed/list-social-test-support"
  );
  const idle = {
    data: [],
    error: null,
    isLoading: false,
    isPending: false,
    isError: false,
    refetch: () => Promise.resolve({}),
  };
  const mutation = { mutate: () => undefined, isPending: false };
  return {
    api: withListSocial(
      {
        useUtils: () => ({
          event: {
            getAll: { invalidate: () => Promise.resolve() },
            getRegisteredEvents: { invalidate: () => Promise.resolve() },
          },
        }),
        event: {
          getAll: { useQuery: () => state.events },
          getRegisteredEvents: { useQuery: () => idle },
          register: { useMutation: () => mutation },
          unregister: { useMutation: () => mutation },
        },
      },
      social,
    ),
  };
});

const meetupEvent = {
  id: "event-meetup",
  title: "Forge night",
  description: "Bring a broken tool",
  type: "meetup",
  startDate: "2099-01-10T18:00:00Z",
  endDate: "2099-01-10T20:00:00Z",
  timezone: "UTC",
  location: "Workshop Hall",
  isOnline: false,
  maxAttendees: null,
};

function loaded(items: unknown[]) {
  return {
    data: { items, totalCount: items.length },
    error: null,
    isLoading: false,
    isPending: false,
    isError: false,
    isFetching: false,
    refetch: vi.fn(),
  };
}

beforeEach(() => {
  state.events = loaded([]);
  social.items = [];
  social.failing = false;
});
afterEach(cleanup);

describe("EventsPage states", () => {
  it("shows a skeleton labelled for events while they load", () => {
    state.events = {
      data: undefined,
      error: null,
      isLoading: true,
      isPending: true,
      isError: false,
      isFetching: true,
      refetch: vi.fn(),
    };
    render(<EventsPage />);
    expect(screen.getByRole("status")).toHaveProperty(
      "textContent",
      "Loading events",
    );
  });

  it("shows the failure with Try again that refetches, and never the raw error text", () => {
    const refetch = vi.fn();
    state.events = {
      data: undefined,
      error: Object.assign(new Error("events table lock wait 30s"), {
        data: { code: "INTERNAL_SERVER_ERROR" },
      }),
      isLoading: false,
      isPending: false,
      isError: true,
      isFetching: false,
      refetch,
    };
    render(<EventsPage />);
    expect(screen.getByRole("alert")).toHaveProperty(
      "textContent",
      expect.stringContaining("Events didn't load"),
    );
    expect(document.body.textContent).not.toContain("table lock");
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it("shows the empty state with one action when no events exist", () => {
    render(<EventsPage />);
    const heading = screen.getByRole("heading", { name: "No events yet" });
    const emptyState = heading.closest<HTMLElement>("[data-variant]")!;
    expect(
      within(emptyState)
        .getByRole("link", { name: /Create event/ })
        .getAttribute("href"),
    ).toBe("/events/create");
    expect(
      within(emptyState).queryAllByRole("link").length +
        within(emptyState).queryAllByRole("button").length,
    ).toBe(1);
  });

  it("offers Clear filters instead when a search hides every event", () => {
    state.events = loaded([meetupEvent]);
    render(<EventsPage />);
    fireEvent.change(screen.getByRole("textbox", { name: "Search events" }), {
      target: { value: "zzz-no-match" },
    });
    expect(
      screen.getByRole("heading", { name: "No matches" }).textContent,
    ).toBe("No matches");
    fireEvent.click(screen.getByRole("button", { name: "Clear filters" }));
    expect(screen.getByRole("article")).toHaveProperty(
      "textContent",
      expect.stringContaining("Forge night"),
    );
  });

  it("lists events with a scheduled state label and one h1", () => {
    state.events = loaded([meetupEvent]);
    render(<EventsPage />);
    const scheduledBadge = within(screen.getByRole("article")).getByText(
      "Scheduled",
    );
    expect(scheduledBadge.getAttribute("data-tone")).toBe("system");
    const headings = screen.getAllByRole("heading", { level: 1 });
    expect(headings).toHaveLength(1);
    expect(headings[0]).toHaveProperty("textContent", "Events");
  });

  it("links each event's title to its own page", () => {
    state.events = loaded([meetupEvent]);
    render(<EventsPage />);
    expect(
      within(screen.getByRole("article"))
        .getByRole("link", { name: "Forge night" })
        .getAttribute("href"),
    ).toBe("/events/event-meetup");
  });

  it("shows the viewer's own day, clock and zone, and wraps long titles and places instead of clipping", () => {
    process.env.TZ = "America/Denver";
    const longTitle =
      "Community developer workshop on building accessible forms for everyone, part two";
    state.events = loaded([
      {
        ...meetupEvent,
        title: longTitle,
        location: "The old mill on Riverside Avenue, second floor, room 4B",
        // 03:00-05:00 UTC on Jan 10 is the evening of Jan 9 in Denver.
        startDate: "2099-01-10T03:00:00Z",
        endDate: "2099-01-10T05:00:00Z",
      },
    ]);
    render(<EventsPage />);
    const row = within(screen.getByRole("article"));

    // The stream's EventWhen: the viewer's own weekday, day, clock and zone.
    row.getByText(/Fri.*9.*8:00 PM/);
    row.getByText("10:00 PM MST");
    const title = row.getByRole("link", { name: longTitle });
    expect(title.parentElement?.className).not.toMatch(/truncate|line-clamp/);
    // An unbroken long place wraps instead of overflowing a 390px card.
    expect(row.getByText(/The old mill/).className).toContain("break-all");
  });

  it("renders each event through the shared feed card with its register action reachable", () => {
    state.events = loaded([meetupEvent]);
    render(<EventsPage />);
    const card = screen.getByRole("article");
    expect(card.hasAttribute("data-feed-item-card")).toBe(true);
    expect(
      within(card)
        .getByRole("link", { name: "Forge night" })
        .getAttribute("href"),
    ).toBe("/events/event-meetup");
    expect(within(card).getByRole("button", { name: "Register" })).toBeTruthy();
  });

  it("uses WCAG AA semantic token badges instead of raw palette colors for webinar and ama events", () => {
    state.events = loaded([
      {
        ...meetupEvent,
        id: "event-webinar",
        title: "Live webinar",
        type: "webinar",
      },
      {
        ...meetupEvent,
        id: "event-ama",
        title: "Ask me anything",
        type: "ama",
      },
    ]);
    render(<EventsPage />);
    const articles = screen.getAllByRole("article");
    const webinarBadge = within(articles[0]!).getByText("webinar");
    const amaBadge = within(articles[1]!).getByText("ama");

    expect(webinarBadge.className).toContain("bg-system/20");
    expect(webinarBadge.className).toContain("text-system");
    expect(webinarBadge.className).not.toContain("text-blue-400");

    expect(amaBadge.className).toContain("bg-warning/20");
    expect(amaBadge.className).toContain("text-warning");
    expect(amaBadge.className).not.toContain("text-orange-400");
  });
});

describe("EventsPage: a row's feed post", () => {
  it("shows the stream card's likes and replies for an object with a post, and none without", () => {
    state.events = loaded([meetupEvent]);
    social.items = [socialPostFor("EVENT", "event-meetup")];
    render(<EventsPage />);
    const article = screen.getByRole("article");
    expect(article.textContent).toMatch(/3\s*likes/);
    expect(article.textContent).toMatch(/2\s*repl/);
    expect(within(article).getByRole("button", { name: /^Like/ })).toBeTruthy();
    cleanup();

    social.items = [];
    render(<EventsPage />);
    const bare = screen.getByRole("article");
    expect(bare.textContent).not.toMatch(/\d\s*likes/);
    expect(within(bare).queryByRole("button", { name: /^Like/ })).toBeNull();
  });
});
