import { describe, expect, it } from "vitest";
import {
  EMPTY_GEO_FILTER,
  geoFilterToInput,
  readGeoFilter,
  roundDevicePosition,
  writeGeoFilter,
} from "./geo-filter";

describe("geo filter in the address bar", () => {
  it("round-trips a shared link and keeps unrelated parameters", () => {
    const filter = {
      center: { lat: 39.74, lng: -104.99, label: "Denver, Colorado" },
      radiusKm: 50,
      workMode: "ON_SITE" as const,
      includeRemote: false,
    };
    const query = writeGeoFilter("tab=roles", filter);
    expect(new URLSearchParams(query).get("tab")).toBe("roles");
    expect(readGeoFilter(query)).toEqual(filter);
  });

  it.each([
    ["lat=abc&lng=1", "a non-numeric latitude"],
    ["lat=91&lng=1", "a latitude out of range"],
    ["lat=1", "a centre with no longitude"],
  ])("ignores %s (%s) instead of querying with it", (query) => {
    expect(readGeoFilter(query).center).toBeNull();
    expect(geoFilterToInput(readGeoFilter(query))).toEqual({});
  });

  it("sends the work mode on its own and the radius only with a centre", () => {
    expect(
      geoFilterToInput({ ...EMPTY_GEO_FILTER, workMode: "REMOTE" }),
    ).toEqual({ workMode: "REMOTE" });
    expect(
      geoFilterToInput({
        ...EMPTY_GEO_FILTER,
        center: { lat: 1, lng: 2, label: "" },
      }),
    ).toEqual({ lat: 1, lng: 2, radiusKm: 25, includeRemote: true });
  });

  it("rounds a device position to about a kilometre", () => {
    expect(roundDevicePosition(39.739236)).toBe(39.74);
  });
});
