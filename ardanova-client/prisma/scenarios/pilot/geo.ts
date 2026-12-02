// Places and work modes for the pilot scenario. Pure: builds Place rows and sets placeId/workMode on the rows.
// See README.md ("Places and work mode"); the rules mirror ardanova-backend-api-mcp .../Application/Geo/AGENTS.md.
import type { Prisma } from "@prisma/client";

import type { ScenarioRows } from "./build";
import { EVENTS, GUILDS, PEOPLE, PROJECTS } from "./scenario";

export type WorkModeName = "REMOTE" | "ON_SITE" | "HYBRID";

interface City {
  name: string;
  latitude: number;
  longitude: number;
  region: string;
  country: string;
  countryCode: string;
}

/** City centres, keyed by the slug of the city name. Only the member snap (below) is ever stored for a person. */
const city = (
  name: string,
  latitude: number,
  longitude: number,
  region: string,
  country: string,
  countryCode: string,
): readonly [string, City] => [
  name
    .toLowerCase()
    .replace(/[^a-z]+/g, "-")
    .replace(/^-|-$/g, ""),
  { name, latitude, longitude, region, country, countryCode },
];

export const CITIES: ReadonlyMap<string, City> = new Map([
  city("Austin", 30.2672, -97.7431, "Texas", "United States", "US"),
  city("Minneapolis", 44.9778, -93.265, "Minnesota", "United States", "US"),
  city("Atlanta", 33.749, -84.388, "Georgia", "United States", "US"),
  city("Portland", 45.5152, -122.6784, "Oregon", "United States", "US"),
  city("Madison", 43.0731, -89.4012, "Wisconsin", "United States", "US"),
  city("Lagos", 6.5244, 3.3792, "Lagos", "Nigeria", "NG"),
  city("Pune", 18.5204, 73.8567, "Maharashtra", "India", "IN"),
  city("Glasgow", 55.8642, -4.2518, "Scotland", "United Kingdom", "GB"),
  city("Amman", 31.9454, 35.9284, "Amman", "Jordan", "JO"),
  city("Oakland", 37.8044, -122.2712, "California", "United States", "US"),
  city("Denver", 39.7392, -104.9903, "Colorado", "United States", "US"),
  city("Cleveland", 41.4993, -81.6944, "Ohio", "United States", "US"),
  city("Gothenburg", 57.7089, 11.9746, "Vastra Gotaland", "Sweden", "SE"),
  city("Accra", 5.6037, -0.187, "Greater Accra", "Ghana", "GH"),
  city("Los Angeles", 34.0522, -118.2437, "California", "United States", "US"),
  city("Lyon", 45.764, 4.8357, "Auvergne-Rhone-Alpes", "France", "FR"),
  city("Enugu", 6.4584, 7.5464, "Enugu", "Nigeria", "NG"),
  city("Warsaw", 52.2297, 21.0122, "Masovian", "Poland", "PL"),
  city("Bergen", 60.3913, 5.3221, "Vestland", "Norway", "NO"),
  city("Salinas", 36.6777, -121.6555, "California", "United States", "US"),
  city("Honolulu", 21.3069, -157.8583, "Hawaii", "United States", "US"),
  city("Trondheim", 63.4305, 10.3951, "Trondelag", "Norway", "NO"),
  city("Casablanca", 33.5731, -7.5898, "Casablanca-Settat", "Morocco", "MA"),
  city("Tallinn", 59.437, 24.7536, "Harju", "Estonia", "EE"),
  city("Durban", -29.8587, 31.0218, "KwaZulu-Natal", "South Africa", "ZA"),
  city("Cardiff", 51.4816, -3.1791, "Wales", "United Kingdom", "GB"),
  city("Cairo", 30.0444, 31.2357, "Cairo", "Egypt", "EG"),
  city("Bristol", 51.4545, -2.5879, "England", "United Kingdom", "GB"),
  city("Turin", 45.0703, 7.6869, "Piedmont", "Italy", "IT"),
  city("Ibadan", 7.3775, 3.947, "Oyo", "Nigeria", "NG"),
  city("Mexico City", 19.4326, -99.1332, "Mexico City", "Mexico", "MX"),
  city("Berlin", 52.52, 13.405, "Berlin", "Germany", "DE"),
  city("Harare", -17.8252, 31.0335, "Harare", "Zimbabwe", "ZW"),
  city("Bengaluru", 12.9716, 77.5946, "Karnataka", "India", "IN"),
  city("Chicago", 41.8781, -87.6298, "Illinois", "United States", "US"),
  city("Seattle", 47.6062, -122.3321, "Washington", "United States", "US"),
  city("Lisbon", 38.7223, -9.1393, "Lisbon", "Portugal", "PT"),
  city("Abuja", 9.0765, 7.3986, "Federal Capital Territory", "Nigeria", "NG"),
  city("Uppsala", 59.8586, 17.6389, "Uppsala", "Sweden", "SE"),
  city("Medellin", 6.2442, -75.5812, "Antioquia", "Colombia", "CO"),
  city("Albuquerque", 35.0844, -106.6504, "New Mexico", "United States", "US"),
  city("Aarhus", 56.1629, 10.2039, "Central Denmark", "Denmark", "DK"),
  city("Brno", 49.1951, 16.6068, "South Moravia", "Czechia", "CZ"),
  city("Nairobi", -1.2921, 36.8219, "Nairobi", "Kenya", "KE"),
  city("Montreal", 45.5017, -73.5673, "Quebec", "Canada", "CA"),
  city("Birmingham", 52.4862, -1.8904, "England", "United Kingdom", "GB"),
  city("Flagstaff", 35.1983, -111.6513, "Arizona", "United States", "US"),
  city("Bologna", 44.4949, 11.3426, "Emilia-Romagna", "Italy", "IT"),
  city("Shenzhen", 22.5431, 114.0579, "Guangdong", "China", "CN"),
  city("Kumasi", 6.6885, -1.6244, "Ashanti", "Ghana", "GH"),
  city("Zurich", 47.3769, 8.5417, "Zurich", "Switzerland", "CH"),
  city("Kyoto", 35.0116, 135.7681, "Kyoto", "Japan", "JP"),
  city("Fresno", 36.7378, -119.7871, "California", "United States", "US"),
  city("Chennai", 13.0827, 80.2707, "Tamil Nadu", "India", "IN"),
  city("Oslo", 59.9139, 10.7522, "Oslo", "Norway", "NO"),
  city("Karachi", 24.8607, 67.0011, "Sindh", "Pakistan", "PK"),
  city("Hobart", -42.8821, 147.3272, "Tasmania", "Australia", "AU"),
  city(
    "San Francisco",
    37.7749,
    -122.4194,
    "California",
    "United States",
    "US",
  ),
  city("Raton", 36.9034, -104.4391, "New Mexico", "United States", "US"),
  city("Detroit", 42.3314, -83.0458, "Michigan", "United States", "US"),
]);

/** Place names that do not contain a city name, mapped to the nearest city the pilot uses. */
const REGION_ALIASES: ReadonlyMap<string, string> = new Map([
  ["maharashtra", "pune"],
  ["central texas", "austin"],
  ["texas, oklahoma or new mexico", "austin"],
  ["northeast ohio", "cleveland"],
  ["ohio and michigan", "detroit"],
  ["rural new mexico", "raton"],
  ["colfax county", "raton"],
  ["sweden, denmark, norway or finland", "gothenburg"],
]);

const CITY_NAMES_LONGEST_FIRST = [...CITIES.entries()].sort(
  ([, a], [, b]) => b.name.length - a.name.length,
);

/** The city a free-text location names (whole words, longest name first), or undefined. */
export function cityKeyInText(text: string): string | undefined {
  const lower = text.toLowerCase();
  for (const [key, entry] of CITY_NAMES_LONGEST_FIRST) {
    if (new RegExp(`\\b${entry.name.toLowerCase()}\\b`).test(lower)) return key;
  }
  for (const [phrase, key] of REGION_ALIASES) {
    if (lower.includes(phrase)) return key;
  }
  return undefined;
}

/** Same rule as GeoMath.SnapToMemberCell (.NET): the centre of a 0.04 degree cell, about 4.4 km. */
export const MEMBER_CELL_DEGREES = 0.04;
export const snapToMemberCell = (value: number): number =>
  Math.round(
    (Math.floor(value / MEMBER_CELL_DEGREES) + 0.5) * MEMBER_CELL_DEGREES * 1e6,
  ) / 1e6;

/** Work mode and place for each project: eight remote, eleven hybrid, eleven on-site, across seventeen cities. */
export const PROJECT_GEO: Readonly<
  Record<string, readonly [WorkModeName, string?, number?]>
> = {
  "plantgeo-regional-atlas": ["HYBRID", "austin", 80],
  "aevani-grower-marketplace": ["ON_SITE", "atlanta", 40],
  "harvest-loss-ledger": ["HYBRID", "pune", 60],
  "crew-site-diary": ["HYBRID", "glasgow", 30],
  "reclaimed-lumber-exchange": ["ON_SITE", "oakland", 35],
  "permit-packet-assistant": ["REMOTE"],
  "block-battery-commons": ["ON_SITE", "honolulu", 25],
  "heat-pump-quote-planner": ["REMOTE"],
  "outage-record": ["HYBRID", "albuquerque", 50],
  "cooperative-member-register": ["REMOTE"],
  "vendor-receipt-books": ["ON_SITE", "turin", 20],
  "savings-circle-ledger": ["HYBRID", "ibadan", 30],
  "crisis-diary-codesign": ["HYBRID", "chicago", 30],
  "referral-loop-tracker": ["REMOTE"],
  "sample-label-custody": ["ON_SITE", "gothenburg", 30],
  "aevani-plant-dispatch": ["ON_SITE", "atlanta", 50],
  "rural-ride-board": ["ON_SITE", "raton", 100],
  "pallet-pool-locator": ["HYBRID", "aarhus", 40],
  "open-tooling-library": ["ON_SITE", "cleveland", 40],
  "machine-health-kit": ["HYBRID", "detroit", 60],
  "batch-trace-textiles": ["ON_SITE", "los-angeles", 40],
  "plantgeo-restoration-planner": ["HYBRID", "austin", 80],
  "open-council-minutes": ["REMOTE"],
  "neighborhood-budget-ledger": ["HYBRID", "cairo", 30],
  "tray-handler-greenhouse": ["ON_SITE", "salinas", 40],
  "fleet-right-of-way": ["HYBRID", "trondheim", 60],
  "lateral-inspection-crawler": ["ON_SITE", "denver", 50],
  "flaky-network-sync": ["REMOTE"],
  "contribution-credit-graph": ["REMOTE"],
  "decision-log-kit": ["REMOTE"],
};

/** Task kinds that happen at the site; the rest (features, design, research, documentation) can be done from anywhere. */
const SITE_KINDS: ReadonlySet<string> = new Set(["m", "t", "o"]);

const placeInput = (
  id: string,
  cityKey: string,
  label: string,
  serviceRadiusKm: number | null,
): Prisma.PlaceCreateManyInput => {
  const entry = CITIES.get(cityKey);
  if (!entry) throw new Error(`Unknown city key ${cityKey}`);
  return {
    id,
    label,
    latitude: entry.latitude,
    longitude: entry.longitude,
    locality: entry.name,
    region: entry.region,
    country: entry.country,
    countryCode: entry.countryCode,
    serviceRadiusKm,
    isApproximate: false,
    source: "manual",
    createdAt: new Date(0),
  };
};

const cityLabel = (cityKey: string): string => {
  const entry = CITIES.get(cityKey)!;
  return `${entry.name}, ${entry.region}, ${entry.country}`;
};

/** Sets placeId, workMode and (members) home area on the rows and appends the Place rows. Deterministic. */
export function applyGeo(rows: ScenarioRows): void {
  const places = rows.places;
  const projectCity = new Map<string, string>();
  const projectMode = new Map<string, WorkModeName>();

  // Members: coarse home area only. The point is snapped exactly as the backend's MemberAreaService does.
  const radii = [10, 25, 25, 50, 100] as const;
  for (const person of PEOPLE) {
    const userId = `pilot-user-${person.key}`;
    const user = rows.users.find((row) => row.id === userId);
    const key = cityKeyInText(person.location);
    if (!user || !key) continue;
    const entry = CITIES.get(key)!;
    const placeId = `pilot-place-home-${person.key}`;
    places.push({
      id: placeId,
      label: `${entry.name}, ${entry.region}, ${entry.country}`,
      latitude: snapToMemberCell(entry.latitude),
      longitude: snapToMemberCell(entry.longitude),
      locality: entry.name,
      region: entry.region,
      country: entry.country,
      countryCode: entry.countryCode,
      serviceRadiusKm: null,
      isApproximate: true,
      source: "manual",
      createdAt: new Date(0),
    });
    user.homePlaceId = placeId;
    user.travelRadiusKm = radii[person.key.length % radii.length];
  }

  for (const project of PROJECTS) {
    const [mode, cityKey, radius] = PROJECT_GEO[project.key] ?? ["REMOTE"];
    projectMode.set(project.key, mode);
    const row = rows.projects.find(
      (candidate) => candidate.id === `pilot-project-${project.key}`,
    )!;
    row.workMode = mode;
    if (mode === "REMOTE" || !cityKey) continue;
    projectCity.set(project.key, cityKey);
    row.placeId = `pilot-place-project-${project.key}`;
    places.push(
      placeInput(row.placeId, cityKey, cityLabel(cityKey), radius ?? null),
    );
  }

  // Tasks: site work follows the project's mode and place; desk work is remote.
  for (const project of PROJECTS) {
    const mode = projectMode.get(project.key) ?? "REMOTE";
    const cityKey = projectCity.get(project.key);
    project.tasks.forEach((task, index) => {
      const row = rows.projectTasks.find(
        (candidate) => candidate.id === `pilot-task-${project.key}-${index}`,
      );
      if (!row || mode === "REMOTE" || !cityKey) return;
      if (!SITE_KINDS.has(task[5])) return;
      row.workMode = mode;
      row.placeId = `pilot-place-task-${project.key}-${index}`;
      places.push(placeInput(row.placeId, cityKey, cityLabel(cityKey), null));
    });
    // Opportunities: remote stays remote ("Remote with ..." becomes hybrid); on-site ones sit where they say, else at the project.
    project.opportunities.forEach((opportunity, index) => {
      const row = rows.opportunities.find(
        (candidate) =>
          candidate.id === `pilot-opportunity-${project.key}-${index}`,
      );
      if (!row) return;
      const named = cityKeyInText(opportunity.location);
      const hybrid = /^remote with/i.test(opportunity.location);
      if (opportunity.remote && !hybrid) {
        row.workMode = "REMOTE";
        return;
      }
      const placeCity = named ?? cityKey;
      if (!placeCity) {
        row.workMode = "REMOTE";
        return;
      }
      row.workMode = hybrid ? "HYBRID" : "ON_SITE";
      row.isRemote = false;
      row.placeId = `pilot-place-opportunity-${project.key}-${index}`;
      places.push(placeInput(row.placeId, placeCity, cityLabel(placeCity), 30));
    });
  }

  // Guilds: all are somewhere; alternate on-site and hybrid.
  GUILDS.forEach((guild, index) => {
    const row = rows.guilds.find(
      (candidate) => candidate.id === `pilot-guild-${guild.key}`,
    );
    const cityKey = cityKeyInText(guild.location);
    if (!row || !cityKey) return;
    row.workMode = index % 2 === 0 ? "ON_SITE" : "HYBRID";
    row.placeId = `pilot-place-guild-${guild.key}`;
    places.push(placeInput(row.placeId, cityKey, cityLabel(cityKey), 40));
  });

  // Events: the format fields stay as they are; only an in-person venue gets a place, labelled with the venue text.
  for (const event of EVENTS) {
    const row = rows.events.find(
      (candidate) => candidate.id === `pilot-event-${event.key}`,
    );
    const cityKey = cityKeyInText(event.location);
    if (!row || !cityKey || /^online$/i.test(event.location.trim())) continue;
    row.placeId = `pilot-place-event-${event.key}`;
    places.push(placeInput(row.placeId, cityKey, event.location, null));
  }
}
