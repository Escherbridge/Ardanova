import { describe, expect, it } from "vitest";

import { buildScenario } from "./build";
import { CITIES, PROJECT_GEO, snapToMemberCell } from "./geo";
import { PEOPLE, PROJECTS } from "./scenario";
import { DEMO_SKILL_TARGETS, resolveSkillSlug } from "./skills";
import { buildSkillTaxonomy } from "../../skills/skill-taxonomy";

const rows = buildScenario(new Date("2026-12-02T09:00:00Z"));
const placeById = new Map(rows.places.map((place) => [place.id!, place]));

describe("places and work mode in the pilot scenario", () => {
  it("gives every on-site or hybrid host a place of its own and no remote host one", () => {
    const hosts = [
      ...rows.projects,
      ...rows.projectTasks,
      ...rows.guilds,
      ...rows.opportunities,
    ];
    for (const host of hosts) {
      if (host.workMode === "REMOTE" || host.workMode === undefined) {
        expect(host.placeId ?? null, host.id).toBeNull();
      } else {
        expect(placeById.has(host.placeId!), `${host.id} place`).toBe(true);
      }
    }
    const used = [
      ...hosts.map((host) => host.placeId),
      ...rows.events.map((event) => event.placeId),
      ...rows.users.map((user) => user.homePlaceId),
    ].filter((id): id is string => Boolean(id));
    // One host per place row: replacing or deleting a host's place never strands another host.
    expect(new Set(used).size).toBe(used.length);
    expect(used.length).toBe(rows.places.length);
  });

  it("spreads projects over remote, hybrid and on-site work across many real cities", () => {
    const modes = PROJECTS.map((project) => PROJECT_GEO[project.key]?.[0]);
    expect(modes.filter((mode) => mode === "REMOTE").length).toBeGreaterThan(5);
    expect(modes.filter((mode) => mode === "HYBRID").length).toBeGreaterThan(5);
    expect(modes.filter((mode) => mode === "ON_SITE").length).toBeGreaterThan(
      5,
    );
    const cities = new Set(
      Object.values(PROJECT_GEO).flatMap(([, city]) => (city ? [city] : [])),
    );
    expect(cities.size).toBeGreaterThanOrEqual(12);
    for (const city of cities) expect(CITIES.has(city), city).toBe(true);
  });

  it("stores only a coarse area for a member: a snapped cell centre, a label without a street", () => {
    expect(rows.users.every((user) => user.homePlaceId)).toBe(true);
    for (const person of PEOPLE) {
      const place = placeById.get(`pilot-place-home-${person.key}`)!;
      expect(place.isApproximate).toBe(true);
      expect(place.serviceRadiusKm).toBeNull();
      expect(place.latitude).toBe(snapToMemberCell(place.latitude));
      expect(place.longitude).toBe(snapToMemberCell(place.longitude));
      expect(place.label).toBe(
        [place.locality, place.region, place.country].join(", "),
      );
    }
    // Same cell rule as GeoMath.SnapToMemberCell: 30.2672 falls in the cell centred on 30.26.
    expect(snapToMemberCell(30.2672)).toBe(30.26);
    expect(snapToMemberCell(-97.7431)).toBe(-97.74);
  });

  it("keeps opportunity work mode in step with isRemote", () => {
    for (const row of rows.opportunities) {
      expect(row.isRemote, row.id).toBe(row.workMode === "REMOTE");
    }
    expect(new Set(rows.opportunities.map((row) => row.workMode))).toEqual(
      new Set(["REMOTE", "ON_SITE", "HYBRID"]),
    );
  });

  it("marks every demo member verified, never PRO", () => {
    expect(
      rows.users.every((user) => user.verificationLevel === "VERIFIED"),
    ).toBe(true);
  });
});

describe("skills drawn from the taxonomy", () => {
  const skillSlugs = new Set(
    buildSkillTaxonomy()
      .filter((node) => node.tier === "SKILL")
      .map((node) => node.slug),
  );

  it("points every mapped word at a real skill node", () => {
    for (const slug of DEMO_SKILL_TARGETS)
      expect(skillSlugs.has(slug), slug).toBe(true);
  });

  it("links most member skills and opportunity skills to the taxonomy", () => {
    const share = (words: string[]) =>
      words.filter((word) => resolveSkillSlug(word)).length / words.length;
    expect(share(rows.userSkills.map((row) => row.skill))).toBeGreaterThan(
      0.55,
    );
    expect(
      share(rows.opportunitySkills.map((row) => row.skill)),
    ).toBeGreaterThan(0.55);
  });
});
