import { describe, expect, it } from "vitest";

import {
  eventZoneOptions,
  formatEventRange,
  localDateKey,
  wallTimeToInstant,
} from "./event-time";

describe("formatEventRange", () => {
  const start = "2027-03-10T17:00:00.000Z";
  const end = "2027-03-10T19:00:00.000Z";

  it.each([
    ["America/Denver", "Wednesday, March 10, 2027, 10:00 AM - 12:00 PM MST"],
    ["Asia/Kolkata", "Wednesday, March 10, 2027, 10:30 PM - 12:30 AM GMT+5:30"],
  ])("shows a viewer in %s their own clock and zone", (zone, expected) => {
    expect(formatEventRange(start, end, "en-US", zone)).toBe(expected);
  });
});

describe("wallTimeToInstant", () => {
  it("round-trips: what the organiser typed is what a viewer in that zone reads back", () => {
    const instant = wallTimeToInstant("2027-03-10", "10:00", "America/Denver");
    expect(
      formatEventRange(instant, instant, "en-US", "America/Denver"),
    ).toMatch(/10:00 AM - 10:00 AM MST$/);
  });

  it("names the calendar day in the viewer's zone, not UTC's", () => {
    expect(
      localDateKey(new Date("2027-03-11T02:00:00Z"), "America/Denver"),
    ).toBe("2027-03-10");
  });
});

describe("eventZoneOptions", () => {
  it("offers the organiser's own zone even when it is not a common one", () => {
    expect(eventZoneOptions("Europe/Lisbon")[0]).toBe("Europe/Lisbon");
    expect(eventZoneOptions("UTC")).not.toContain("Europe/Lisbon");
  });
});
