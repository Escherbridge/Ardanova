import { afterEach, describe, expect, it } from "vitest";

import {
  dateOnlyToInstant,
  daysUntilDateOnly,
  formatDateOnly,
  isDateOnlyPast,
} from "./utils";

const originalTimeZone = process.env.TZ;
const viewerTimeZones = [
  "America/Denver",
  "Asia/Tokyo",
  "UTC",
  "Pacific/Kiritimati",
];

function inTimeZone<T>(timeZone: string, run: () => T): T {
  process.env.TZ = timeZone;
  return run();
}

afterEach(() => {
  if (originalTimeZone === undefined) delete process.env.TZ;
  else process.env.TZ = originalTimeZone;
});

describe("formatDateOnly", () => {
  it.each(viewerTimeZones)("shows the stored calendar date in %s", (zone) => {
    const shown = inTimeZone(zone, () =>
      formatDateOnly(
        "2026-03-10T00:00:00.000Z",
        { dateStyle: "medium" },
        "en-US",
      ),
    );
    expect(shown).toBe("Mar 10, 2026");
  });

  it("differs from the viewer-local rendering west of UTC (the bug)", () => {
    const local = inTimeZone("America/Denver", () =>
      new Date("2026-03-10T00:00:00.000Z").toLocaleDateString("en-US", {
        dateStyle: "medium",
      }),
    );
    expect(local).toBe("Mar 9, 2026");
  });

  it.each([null, undefined, "", "not a date"])(
    "renders %j as empty",
    (value) => {
      expect(formatDateOnly(value)).toBe("");
    },
  );
});

describe("dateOnlyToInstant", () => {
  it.each(viewerTimeZones)(
    "is midnight UTC of the picked date in %s",
    (zone) => {
      expect(inTimeZone(zone, () => dateOnlyToInstant("2026-03-10"))).toBe(
        "2026-03-10T00:00:00.000Z",
      );
    },
  );

  it("round-trips through the display in every zone", () => {
    for (const zone of viewerTimeZones) {
      const shown = inTimeZone(zone, () =>
        formatDateOnly(
          dateOnlyToInstant("2026-12-31"),
          { dateStyle: "medium" },
          "en-US",
        ),
      );
      expect(shown).toBe("Dec 31, 2026");
    }
  });

  it.each([
    "",
    "2026-3-10",
    "2026-02-30",
    "10/03/2026",
    "2026-03-10T00:00:00Z",
  ])("refuses %j", (value) => {
    expect(() => dateOnlyToInstant(value)).toThrow(RangeError);
  });
});

describe("calendar-date comparison", () => {
  const deadline = "2026-03-10T00:00:00.000Z";

  it("is not past on the due day for a viewer west of UTC", () => {
    // 10 Mar 20:00 in Denver is already 11 Mar 03:00 UTC.
    const now = new Date("2026-03-11T03:00:00.000Z");
    inTimeZone("America/Denver", () => {
      expect(daysUntilDateOnly(deadline, now)).toBe(0);
      expect(isDateOnlyPast(deadline, now)).toBe(false);
    });
  });

  it("is past the day after, and due tomorrow the day before", () => {
    inTimeZone("America/Denver", () => {
      expect(
        isDateOnlyPast(deadline, new Date("2026-03-11T08:00:00.000Z")),
      ).toBe(true);
      expect(
        daysUntilDateOnly(deadline, new Date("2026-03-09T12:00:00.000Z")),
      ).toBe(1);
    });
  });

  it("is not past on the due day for a viewer east of UTC", () => {
    // 10 Mar 08:00 in Tokyo is 9 Mar 23:00 UTC.
    const now = new Date("2026-03-09T23:00:00.000Z");
    inTimeZone("Asia/Tokyo", () => {
      expect(daysUntilDateOnly(deadline, now)).toBe(0);
      expect(isDateOnlyPast(deadline, now)).toBe(false);
    });
  });

  it("treats a missing value as neither past nor countable", () => {
    expect(isDateOnlyPast(null)).toBe(false);
    expect(daysUntilDateOnly(undefined)).toBeNull();
  });
});
