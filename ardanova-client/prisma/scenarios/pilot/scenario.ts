// The whole pilot scenario in one place: the data files and their cross-reference lookups.
import { REFERENCE_TAG_SLUGS } from "../../../src/lib/taxonomy/tag-reference";
import { EVENTS } from "./events";
import { GUILDS } from "./guilds";
import { PEOPLE } from "./people";
import { POSTS } from "./posts";
import { PRODUCTS } from "./products";
import { AGRICULTURE } from "./projects/agriculture";
import { CONSTRUCTION } from "./projects/construction";
import { ENERGY } from "./projects/energy";
import { FINANCE } from "./projects/finance";
import { HEALTH } from "./projects/health";
import { LOGISTICS } from "./projects/logistics";
import { MANUFACTURING } from "./projects/manufacturing";
import { PUBLIC_SECTOR } from "./projects/public-sector";
import { ROBOTICS } from "./projects/robotics";
import { SOFTWARE } from "./projects/software";
import { PROPOSALS } from "./proposals";
import type { PersonSpec, ProjectSpec } from "./types";

export const PROJECTS: readonly ProjectSpec[] = [
  ...AGRICULTURE,
  ...CONSTRUCTION,
  ...MANUFACTURING,
  ...ROBOTICS,
  ...ENERGY,
  ...PUBLIC_SECTOR,
  ...FINANCE,
  ...SOFTWARE,
  ...HEALTH,
  ...LOGISTICS,
];

export {
  EVENTS,
  GUILDS,
  PEOPLE,
  POSTS,
  PRODUCTS,
  PROPOSALS,
  REFERENCE_TAG_SLUGS,
};

export const PERSON_BY_KEY: ReadonlyMap<string, PersonSpec> = new Map(
  PEOPLE.map((person) => [person.key, person]),
);
export const PROJECT_BY_KEY: ReadonlyMap<string, ProjectSpec> = new Map(
  PROJECTS.map((project) => [project.key, project]),
);
