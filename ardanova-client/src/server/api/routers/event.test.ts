import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));

const { currentSession, events } = vi.hoisted(() => ({
  currentSession: vi.fn<() => Promise<unknown>>(),
  events: { create: vi.fn() },
}));

vi.mock("~/server/auth", () => ({ auth: currentSession }));
vi.mock("~/lib/api", () => ({ apiClient: { events } }));

import { createCallerFactory, createTRPCContext } from "~/server/api/trpc";
import { eventRouter } from "./event";

async function organiser() {
  currentSession.mockResolvedValue({
    expires: "2099-01-01T00:00:00Z",
    user: { id: "user-host" },
  });
  return createCallerFactory(eventRouter)(
    await createTRPCContext({ headers: new Headers() }),
  );
}

const baseEvent = {
  title: "Raising day",
  description: "Bring gloves and a lunch for everyone.",
  type: "workshop",
  format: "virtual",
  date: "2027-03-10",
  startTime: "10:00",
} as const;

describe("event.create times", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    events.create.mockResolvedValue({ data: { id: "event-1" } });
  });

  // Rows: the wall time the organiser typed, the zone they chose, and the instant it names.
  it.each([
    ["America/Denver", "2027-03-10T17:00:00.000Z"],
    ["UTC", "2027-03-10T10:00:00.000Z"],
    ["Asia/Kolkata", "2027-03-10T04:30:00.000Z"],
    ["Pacific/Auckland", "2027-03-09T21:00:00.000Z"],
    ["PST", "2027-03-10T18:00:00.000Z"],
  ])(
    "stores 10:00 on 2027-03-10 in %s as the instant %s, whatever zone the server runs in",
    async (timezone, instant) => {
      await (await organiser()).create({ ...baseEvent, timezone });

      const sent = events.create.mock.calls[0][0] as {
        startDate: string;
        endDate: string;
        timezone: string;
      };
      expect(sent.startDate).toBe(instant);
      expect(Date.parse(sent.endDate) - Date.parse(sent.startDate)).toBe(
        2 * 60 * 60 * 1000,
      );
    },
  );

  it("keeps the clock reading across a daylight-saving change", async () => {
    await (
      await organiser()
    ).create({
      ...baseEvent,
      date: "2027-03-14",
      endTime: "12:00",
      timezone: "America/Denver",
    });
    const sent = events.create.mock.calls[0][0] as {
      startDate: string;
      endDate: string;
    };
    // Clocks went forward on 2027-03-14: 10:00 is now UTC-6.
    expect(sent.startDate).toBe("2027-03-14T16:00:00.000Z");
    expect(sent.endDate).toBe("2027-03-14T18:00:00.000Z");
  });

  it("refuses a zone that does not exist instead of guessing", async () => {
    await expect(
      (await organiser()).create({ ...baseEvent, timezone: "Mars/Olympus" }),
    ).rejects.toMatchObject({ code: "BAD_REQUEST" });
    expect(events.create).not.toHaveBeenCalled();
  });

  it("refuses an end time at or before the start, naming the problem", async () => {
    await expect(
      (await organiser()).create({
        ...baseEvent,
        endTime: "09:00",
        timezone: "UTC",
      }),
    ).rejects.toMatchObject({
      code: "BAD_REQUEST",
      message: "The end time must be after the start time.",
    });
    expect(events.create).not.toHaveBeenCalled();
  });

  it("refuses a start that has already passed", async () => {
    await expect(
      (await organiser()).create({
        ...baseEvent,
        date: "2020-01-01",
        timezone: "UTC",
      }),
    ).rejects.toMatchObject({ code: "BAD_REQUEST" });
    expect(events.create).not.toHaveBeenCalled();
  });
});
