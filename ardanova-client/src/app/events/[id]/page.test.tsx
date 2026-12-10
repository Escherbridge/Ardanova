// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { renderWithTrpcEdge } from "~/components/feed/trpc-test-edge";

import EventDetailPage from "./page";

const session = vi.hoisted(() => ({
  user: { id: "user-ada" } as { id: string } | null,
}));

const navigation = vi.hoisted(() => ({ push: vi.fn() }));
vi.mock("next/navigation", () => ({
  useParams: () => ({ id: "event-raising" }),
  usePathname: () => "/events/event-raising",
  useRouter: () => ({ push: navigation.push }),
}));
vi.mock("next-auth/react", () => ({
  useSession: () => ({
    status: session.user ? "authenticated" : "unauthenticated",
    data: session.user ? { user: session.user } : null,
  }),
}));

const raisingDay = {
  id: "event-raising",
  title: "Raising day",
  description: "Bring gloves and a lunch.",
  type: "WORKSHOP",
  startDate: "2099-01-10T18:00:00Z",
  endDate: "2099-01-10T20:00:00Z",
  timezone: "UTC",
  location: "Workshop Hall",
  isOnline: false,
  meetingUrl: "https://meet.example/raising",
  maxAttendees: 3,
  organizerId: "user-host",
  organizer: { name: "Hana Host" },
};

const attendee = (userId: string, status = "REGISTERED") => ({
  id: `att-${userId}`,
  userId,
  eventId: "event-raising",
  status,
});

/** The reads and writes the page makes; `registered` is what the member's registrations say. */
function edge(
  options: {
    event?: () => unknown;
    attendees?: unknown[];
    registered?: unknown[];
  } = {},
) {
  let registered = options.registered ?? [];
  let attendees = options.attendees ?? [attendee("user-x")];
  return {
    // The server blanks the join link for anyone who is not registered or hosting.
    "event.getById":
      options.event ??
      (() =>
        registered.length > 0 || session.user?.id === raisingDay.organizerId
          ? raisingDay
          : { ...raisingDay, meetingUrl: null }),
    "event.getAttendees": () => attendees,
    "event.getRegisteredEvents": () => registered,
    "event.register": () => {
      registered = [raisingDay];
      attendees = [...attendees, attendee("user-ada")];
      return { success: true, eventId: "event-raising" };
    },
    "event.unregister": () => {
      registered = [];
      attendees = attendees.filter(
        (entry) => (entry as { userId: string }).userId !== "user-ada",
      );
      return { success: true };
    },
    "event.delete": () => ({ success: true }),
    "event.getAll": () => ({ items: [], totalCount: 0 }),
    "feed.publish": () => ({
      cardId: "card-1",
      outcome: "Created",
      subjectKind: "EVENT",
      subjectId: "event-raising",
      audience: "PUBLIC",
    }),
  };
}

beforeEach(() => {
  navigation.push.mockClear();
  session.user = { id: "user-ada" };
  process.env.TZ = "America/Denver";
});
afterEach(cleanup);

describe("Event page", () => {
  it("shows the title, when, where, host, attendee count and description", async () => {
    renderWithTrpcEdge(<EventDetailPage />, edge());

    await screen.findByRole("heading", { level: 1, name: "Raising day" });
    screen.getByText("Workshop Hall");
    screen.getByText("Bring gloves and a lunch.");
    expect(
      screen.getByRole("link", { name: "Hana Host" }).getAttribute("href"),
    ).toBe("/dashboard/profile/user-host");
    await screen.findByText("1 of 3");
    // 18:00-20:00 UTC read in the viewer's own zone, with that zone named.
    screen.getByText(/January 10, 2099, 11:00 AM - 1:00 PM MST$/);
    screen.getByText("Scheduled");
  });

  it("counts only the people still coming", async () => {
    renderWithTrpcEdge(
      <EventDetailPage />,
      edge({
        attendees: [
          attendee("user-x"),
          attendee("user-y", "CANCELLED"),
          attendee("user-z", "cancelled"),
        ],
      }),
    );
    await screen.findByText("1 of 3");
  });

  it("registers the member, then offers Unregister and the join link", async () => {
    const { calls } = renderWithTrpcEdge(<EventDetailPage />, edge());
    const register = await screen.findByRole("button", { name: "Register" });
    expect(screen.queryByText("https://meet.example/raising")).toBeNull();

    fireEvent.click(register);

    await screen.findByRole("button", { name: "Unregister" });
    expect(
      calls
        .filter((call) => call.path === "event.register")
        .map((c) => c.input),
    ).toEqual([{ eventId: "event-raising" }]);
    await screen.findByText("2 of 3");
    // The join link is for people who are coming.
    screen.getByText("https://meet.example/raising");
  });

  it("renders a script-scheme join link as text, never as a link", async () => {
    session.user = { id: "user-host" };
    renderWithTrpcEdge(
      <EventDetailPage />,
      edge({
        event: () => ({
          ...raisingDay,
          meetingUrl: "javascript:alert(document.cookie)",
        }),
      }),
    );
    await screen.findByText("javascript:alert(document.cookie)");
    const hrefs = screen
      .queryAllByRole("link")
      .map((link) => link.getAttribute("href") ?? "");
    expect(hrefs.some((href) => href.startsWith("javascript:"))).toBe(false);
  });

  it("links an https join link safely for the organizer", async () => {
    session.user = { id: "user-host" };
    renderWithTrpcEdge(<EventDetailPage />, edge());
    const link = await screen.findByRole("link", {
      name: "https://meet.example/raising",
    });
    expect(link.getAttribute("href")).toBe("https://meet.example/raising");
    expect(link.getAttribute("rel")).toBe("noopener noreferrer");
  });

  it("is full for everyone who has not registered", async () => {
    renderWithTrpcEdge(
      <EventDetailPage />,
      edge({
        attendees: [attendee("a"), attendee("b"), attendee("c")],
      }),
    );
    const full = await screen.findByRole<HTMLButtonElement>("button", {
      name: "Event is full",
    });
    expect(full.disabled).toBe(true);
  });

  it("offers no RSVP once the event is over", async () => {
    renderWithTrpcEdge(
      <EventDetailPage />,
      edge({
        event: () => ({
          ...raisingDay,
          startDate: "2020-01-10T18:00:00Z",
          endDate: "2020-01-10T20:00:00Z",
        }),
      }),
    );
    await screen.findByRole("heading", { level: 1, name: "Raising day" });
    screen.getByText("Ended");
    expect(screen.queryByRole("button", { name: "Register" })).toBeNull();
  });

  it("sends a signed-out reader to sign in, back to this event", async () => {
    session.user = null;
    renderWithTrpcEdge(<EventDetailPage />, edge());
    const link = await screen.findByRole("link", {
      name: "Sign in to register",
    });
    expect(link.getAttribute("href")).toBe(
      "/auth/signin?callbackUrl=%2Fevents%2Fevent-raising",
    );
  });

  it("lets only the organizer share it to the feed, and says who can see it", async () => {
    session.user = { id: "user-host" };
    const { calls } = renderWithTrpcEdge(<EventDetailPage />, edge());

    fireEvent.click(
      await screen.findByRole("button", { name: "Share to feed" }),
    );
    fireEvent.click(screen.getByRole("button", { name: "Share" }));

    await waitFor(() =>
      expect(
        calls
          .filter((call) => call.path === "feed.publish")
          .map((c) => c.input),
      ).toEqual([{ subjectKind: "EVENT", subjectId: "event-raising" }]),
    );
    await screen.findByText(/^Posted\. Visible to /);
    // The organizer is not asked to RSVP to their own event.
    expect(screen.queryByRole("button", { name: "Register" })).toBeNull();
  });

  it("lets the organizer delete the event after a confirm that states the consequence, then leaves the page", async () => {
    session.user = { id: "user-host" };
    const { calls } = renderWithTrpcEdge(<EventDetailPage />, edge());

    fireEvent.click(
      await screen.findByRole("button", { name: "Delete event" }),
    );
    screen.getByText(/Its registrations go with it and it leaves the feed/);
    expect(calls.some((call) => call.path === "event.delete")).toBe(false);
    fireEvent.click(
      within(screen.getByRole("dialog")).getByRole("button", {
        name: "Delete event",
      }),
    );

    await waitFor(() =>
      expect(navigation.push).toHaveBeenCalledWith("/events"),
    );
    expect(
      calls.filter((call) => call.path === "event.delete").map((c) => c.input),
    ).toEqual([{ id: "event-raising" }]);
  });

  it("offers no delete to anyone but the organizer", async () => {
    renderWithTrpcEdge(<EventDetailPage />, edge());
    await screen.findByRole("heading", { level: 1, name: "Raising day" });
    expect(screen.queryByRole("button", { name: "Delete event" })).toBeNull();
  });

  it("does not offer Share to feed to a guest of the event", async () => {
    renderWithTrpcEdge(<EventDetailPage />, edge());
    await screen.findByRole("heading", { level: 1, name: "Raising day" });
    expect(screen.queryByRole("button", { name: "Share to feed" })).toBeNull();
  });

  it("says so, with a retry, when the event does not load", async () => {
    let attempts = 0;
    renderWithTrpcEdge(
      <EventDetailPage />,
      edge({
        event: () => {
          attempts += 1;
          if (attempts === 1) throw new Error("Event not found");
          return raisingDay;
        },
      }),
    );
    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toContain("Event didn't load");
    expect(alert.textContent).not.toContain("Event not found");

    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    await screen.findByRole("heading", { level: 1, name: "Raising day" });
  });

  it("shows a loading state while the event is read", async () => {
    renderWithTrpcEdge(<EventDetailPage />, {
      ...edge(),
      "event.getById": () => new Promise(() => undefined),
    });
    await screen.findByText("Loading event");
  });

  it("keeps valid <dl> child structure and wraps long unbroken descriptions", async () => {
    const unbroken = "e".repeat(120);
    renderWithTrpcEdge(
      <EventDetailPage />,
      edge({
        event: () => ({ ...raisingDay, description: unbroken }),
      }),
    );

    await screen.findByRole("heading", { level: 1, name: "Raising day" });
    const dl = document.querySelector("dl");
    expect(dl).toBeTruthy();
    for (const group of Array.from(dl!.children)) {
      expect(group.tagName).toBe("DIV");
      const childTags = Array.from(group.children).map((el) => el.tagName);
      expect(childTags).toEqual(["DT", "DD"]);
    }

    const desc = screen.getByText(unbroken);
    expect(desc.className).toContain("break-words");
    expect(desc.className).toContain("[overflow-wrap:anywhere]");
  });
});
