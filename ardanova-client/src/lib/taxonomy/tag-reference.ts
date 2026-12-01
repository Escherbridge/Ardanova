// Reference tags: meaning for hashtags and project tags. See src/lib/AGENTS.md §Tag metadata.

export const TAG_KINDS = ["INDUSTRY", "SKILL", "TOPIC", "IMPACT_AREA"] as const;
export type TagKind = (typeof TAG_KINDS)[number];

/** Semantic colour tokens from the app palette (globals.css); the client maps each to classes. */
export const TAG_COLOR_TOKENS = [
  "primary",
  "system",
  "success",
  "warning",
  "accent",
  "muted",
  "neon-cyan",
  "neon-green",
  "neon-yellow",
  "neon-purple",
] as const;
export type TagColorToken = (typeof TAG_COLOR_TOKENS)[number];

export interface ReferenceTag {
  slug: string;
  label: string;
  kind: TagKind;
  description: string;
  /** Slug of the broader tag, when there is one. */
  parent?: string;
  /** For an INDUSTRY: the Project.categories code it groups. */
  sectorCode?: string;
  colorToken?: TagColorToken;
}

type Industry = Omit<ReferenceTag, "kind" | "sectorCode" | "colorToken"> & {
  sectorCode: string;
  colorToken: TagColorToken;
};

const industry = (tag: Industry): ReferenceTag => ({
  ...tag,
  kind: "INDUSTRY",
});

/** The ten PrimusNeo industries (https://primusneo.com/industries). */
const INDUSTRIES: ReferenceTag[] = [
  industry({
    slug: "construction",
    label: "Construction and built environment",
    description:
      "Building, renovating and maintaining structures, from one-room repairs to site-wide programs.",
    sectorCode: "CONSTRUCTION",
    colorToken: "warning",
  }),
  industry({
    slug: "manufacturing",
    label: "Manufacturing and industrial production",
    description:
      "Making and assembling goods, from one-off parts to repeat batches.",
    sectorCode: "MANUFACTURING",
    colorToken: "system",
  }),
  industry({
    slug: "agriculture-food",
    label: "Agriculture and food systems",
    description:
      "Growing, handling and selling plants and food, and the land they depend on.",
    sectorCode: "AGRICULTURE",
    colorToken: "success",
  }),
  industry({
    slug: "robotics",
    label: "Robotics and autonomous systems",
    description:
      "Machines that sense, move and decide in shared physical space.",
    sectorCode: "ROBOTICS",
    colorToken: "neon-purple",
  }),
  industry({
    slug: "energy-utilities",
    label: "Energy and utilities",
    description:
      "Producing, storing, saving and distributing power, heat and water.",
    sectorCode: "ENERGY",
    colorToken: "neon-yellow",
  }),
  industry({
    slug: "public-sector",
    label: "Governance and public sector",
    description:
      "Local government, public records, public land and civic participation.",
    sectorCode: "CIVIC",
    colorToken: "accent",
  }),
  industry({
    slug: "finance",
    label: "Finance and investing",
    description:
      "Record keeping, shared ownership and money handling for small organizations.",
    sectorCode: "FINANCE",
    colorToken: "neon-green",
  }),
  industry({
    slug: "software",
    label: "Technology and software",
    description:
      "Software, developer tools and the practices of teams that build them.",
    sectorCode: "TECHNOLOGY",
    colorToken: "neon-cyan",
  }),
  industry({
    slug: "health-life-sciences",
    label: "Healthcare and life sciences",
    description:
      "Care delivery, patient experience, laboratories and health research.",
    sectorCode: "HEALTHCARE",
    colorToken: "primary",
  }),
  industry({
    slug: "logistics-mobility",
    label: "Logistics and mobility",
    description: "Moving people and goods, and the handoffs in between.",
    sectorCode: "TRANSPORT_LOGISTICS",
    colorToken: "muted",
  }),
];

/** [slug, label, parent industry or null, description] */
type TopicRow = readonly [string, string, string | null, string];

const TOPICS: readonly TopicRow[] = [
  [
    "plant-data",
    "Plant data",
    "agriculture-food",
    "Regional records of which plants grow where, and how well.",
  ],
  [
    "marketplace",
    "Marketplace",
    "agriculture-food",
    "Listing, finding and buying from independent sellers.",
  ],
  [
    "provenance",
    "Provenance and traceability",
    "agriculture-food",
    "Knowing where a plant, batch or part came from and who handled it.",
  ],
  [
    "post-harvest",
    "Post-harvest handling",
    "agriculture-food",
    "Storage, grading and cooling between field and buyer.",
  ],
  [
    "geospatial",
    "Geospatial mapping",
    "software",
    "Maps, layers and location data tied to real places.",
  ],
  [
    "offline-first",
    "Offline-first",
    "software",
    "Works with no signal and syncs when a connection returns.",
  ],
  [
    "open-source",
    "Open source",
    "software",
    "Code and specifications published for anyone to use and improve.",
  ],
  [
    "contribution-records",
    "Contribution records",
    "software",
    "A fair, checkable record of who contributed what.",
  ],
  [
    "decision-records",
    "Decision records",
    "software",
    "Writing down what was decided, by whom and why.",
  ],
  [
    "land-restoration",
    "Land restoration",
    "public-sector",
    "Returning degraded land to healthy native cover.",
  ],
  [
    "open-records",
    "Open records",
    "public-sector",
    "Public documents that people can search and read.",
  ],
  [
    "participatory-budgeting",
    "Participatory budgeting",
    "public-sector",
    "Residents decide how a share of a public budget is spent.",
  ],
  [
    "site-records",
    "Site records",
    "construction",
    "Daily logs, photos and punch lists from the job site.",
  ],
  [
    "salvage-reuse",
    "Salvage and reuse",
    "construction",
    "Keeping usable materials out of the skip.",
  ],
  [
    "permitting",
    "Permitting",
    "construction",
    "Preparing and tracking applications to the building authority.",
  ],
  [
    "shared-tooling",
    "Shared tooling",
    "manufacturing",
    "Fixtures, dies and machines used by more than one shop.",
  ],
  [
    "condition-monitoring",
    "Condition monitoring",
    "manufacturing",
    "Watching machine health to service before it fails.",
  ],
  [
    "batch-traceability",
    "Batch traceability",
    "manufacturing",
    "Linking every finished batch to its inputs and steps.",
  ],
  [
    "fleet-coordination",
    "Fleet coordination",
    "robotics",
    "Many machines from different makers sharing one floor.",
  ],
  [
    "inspection",
    "Inspection",
    "robotics",
    "Looking inside places people cannot easily reach.",
  ],
  [
    "greenhouse-automation",
    "Greenhouse automation",
    "robotics",
    "Machines that move, tend and count plants under cover.",
  ],
  [
    "community-energy",
    "Community energy",
    "energy-utilities",
    "Power equipment owned and run by the people who use it.",
  ],
  [
    "heat-pumps",
    "Heat pumps",
    "energy-utilities",
    "Efficient electric heating and cooling for homes.",
  ],
  [
    "resilience",
    "Resilience",
    "energy-utilities",
    "Keeping essential services running through outages and storms.",
  ],
  [
    "cooperative-finance",
    "Cooperative finance",
    "finance",
    "Records and rules for organizations their members own.",
  ],
  [
    "bookkeeping",
    "Bookkeeping",
    "finance",
    "Keeping honest books for a small business.",
  ],
  [
    "savings-circles",
    "Savings circles",
    "finance",
    "Groups that pool and take turns receiving their own savings.",
  ],
  [
    "co-design",
    "Co-design",
    "health-life-sciences",
    "Designing with the people affected, not for them.",
  ],
  [
    "care-coordination",
    "Care coordination",
    "health-life-sciences",
    "Making sure a referral or plan reaches the next provider.",
  ],
  [
    "lab-operations",
    "Lab operations",
    "health-life-sciences",
    "Samples, labels, freezers and the paperwork around them.",
  ],
  [
    "last-mile",
    "Last mile",
    "logistics-mobility",
    "The final leg from a hub to a doorstep or pickup point.",
  ],
  [
    "shared-rides",
    "Shared rides",
    "logistics-mobility",
    "Neighbors and volunteers moving other neighbors.",
  ],
  [
    "reuse-logistics",
    "Reuse logistics",
    "logistics-mobility",
    "Getting reusable crates, pallets and containers back into use.",
  ],
  [
    "pilot-demo",
    "Pilot demo data",
    null,
    "Marks sample projects and people from the pilot demo scenario.",
  ],
];

/** [slug, label, description] */
const SKILLS: readonly (readonly [string, string, string])[] = [
  ["gis", "GIS", "Working with spatial data, layers and map tooling."],
  [
    "backend-engineering",
    "Backend engineering",
    "Services, databases and APIs.",
  ],
  [
    "mobile-development",
    "Mobile development",
    "Phone and tablet apps, including offline use.",
  ],
  [
    "data-engineering",
    "Data engineering",
    "Pipelines, cleaning and storage of large datasets.",
  ],
  [
    "embedded-systems",
    "Embedded systems",
    "Firmware and electronics for small devices.",
  ],
  [
    "mechanical-design",
    "Mechanical design",
    "Parts, assemblies and how they are made.",
  ],
  ["ux-research", "UX research", "Learning how people actually do the work."],
  [
    "community-organizing",
    "Community organizing",
    "Bringing groups of people together around a shared aim.",
  ],
  ["grant-writing", "Grant writing", "Funding applications and reporting."],
  [
    "supply-chain",
    "Supply chain",
    "Sourcing, inventory and movement of goods.",
  ],
  ["electrical", "Electrical work", "Wiring, panels and power equipment."],
  [
    "horticulture",
    "Horticulture",
    "Growing and caring for plants, from seed to sale.",
  ],
  [
    "machine-learning",
    "Machine learning",
    "Models trained on examples, and checking they work.",
  ],
  ["accounting", "Accounting", "Books, reporting and compliance."],
];

/** [slug, label, description] */
const IMPACT_AREAS: readonly (readonly [string, string, string])[] = [
  [
    "climate-resilience",
    "Climate resilience",
    "Helping places and people cope with heat, storms and drought.",
  ],
  ["food-security", "Food security", "Reliable access to good food."],
  [
    "health-access",
    "Health access",
    "Getting care to people who struggle to reach it.",
  ],
  [
    "local-economy",
    "Local economy",
    "Money and work that stay in the community.",
  ],
  [
    "public-trust",
    "Public trust",
    "People being able to check what their institutions did.",
  ],
  ["waste-reduction", "Waste reduction", "Less thrown away, more reused."],
  [
    "workforce",
    "Workforce",
    "Skills, training and fair work for the people doing the job.",
  ],
  [
    "biodiversity",
    "Biodiversity",
    "Keeping a wide variety of native plants and animals.",
  ],
  ["safety", "Safety", "Fewer injuries and fewer near misses."],
  ["affordability", "Affordability", "Bringing costs within reach."],
];

const IMPACT_COLORS: TagColorToken[] = [
  "success",
  "warning",
  "primary",
  "neon-green",
  "accent",
  "system",
  "neon-cyan",
  "success",
  "primary",
  "neon-yellow",
];

const SKILL_COLOR: TagColorToken = "muted";

const industryColor = (slug: string | null): TagColorToken =>
  INDUSTRIES.find((tag) => tag.slug === slug)?.colorToken ?? "muted";

export const REFERENCE_TAGS: readonly ReferenceTag[] = [
  ...INDUSTRIES,
  ...TOPICS.map(
    ([slug, label, parent, description]): ReferenceTag => ({
      slug,
      label,
      kind: "TOPIC",
      description,
      ...(parent ? { parent } : {}),
      colorToken: industryColor(parent),
    }),
  ),
  ...SKILLS.map(
    ([slug, label, description]): ReferenceTag => ({
      slug,
      label,
      kind: "SKILL",
      description,
      colorToken: SKILL_COLOR,
    }),
  ),
  ...IMPACT_AREAS.map(
    ([slug, label, description], index): ReferenceTag => ({
      slug,
      label,
      kind: "IMPACT_AREA",
      description,
      colorToken: IMPACT_COLORS[index],
    }),
  ),
];

export const REFERENCE_TAG_SLUGS: ReadonlySet<string> = new Set(
  REFERENCE_TAGS.map((tag) => tag.slug),
);

export const INDUSTRY_TAGS = INDUSTRIES;
