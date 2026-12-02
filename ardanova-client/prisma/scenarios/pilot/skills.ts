// Maps the scenario's plain skill words to slugs of the seeded skill taxonomy (prisma/skills). Pure.
import { buildSkillTaxonomy, slugifySkill } from "../../skills/skill-taxonomy";

/** Demo wording that is not itself a taxonomy label or alias. Words with no honest match stay free text. */
const DEMO_SKILL_SLUGS: Readonly<Record<string, string>> = {
  "field surveys": "field-data-collection",
  "field survey": "field-data-collection",
  postgis: "postgresql",
  "api design": "rest-api-design",
  inventory: "inventory-management",
  research: "qualitative-research",
  "soil science": "soil-health-building",
  "prairie restoration": "native-plant-propagation",
  restoration: "wildlife-habitat-management",
  "restoration planning": "wildlife-habitat-management",
  "supply chain": "supply-chain-planning",
  "excel modelling": "excel",
  "cold chain": "cold-chain-logistics",
  "site management": "construction-management",
  writing: "article-writing",
  "specification writing": "technical-writing",
  documentation: "technical-documentation",
  permitting: "zoning-and-permitting",
  forklift: "forklift-operation",
  "project management": "technical-project-management",
  "cnc machining": "machining",
  estimating: "construction-estimating",
  lean: "lean-manufacturing",
  "plc basics": "plc-programming",
  training: "vocational-training",
  "apprenticeship training": "apprenticeship-coordination",
  apprenticeship: "apprenticeship-coordination",
  firmware: "embedded-systems",
  "low power design": "embedded-systems",
  sensors: "sensor-data-logging",
  mechatronics: "mechanical-engineering",
  labeling: "data-labeling",
  "pipe inspection": "quality-inspection",
  inspection: "building-inspection",
  "building code": "building-inspection",
  "field repair": "hardware-repair",
  safety: "occupational-safety",
  "lab safety": "occupational-safety",
  irrigation: "irrigation-design",
  "crop planning": "cover-cropping",
  agronomy: "regenerative-agriculture",
  "organic systems": "regenerative-agriculture",
  outreach: "community-management",
  "community outreach": "community-management",
  "power electronics": "electrical-engineering",
  electrical: "electrical-engineering",
  "electrical install": "electrical-troubleshooting",
  "battery systems": "power-systems",
  "hvac install": "hvac-installation",
  "solar programs": "solar-installation",
  modelling: "data-modeling",
  dashboards: "dashboard-design",
  "public meetings": "public-speaking",
  accessibility: "accessibility-testing",
  "open data": "open-data-publishing",
  "geospatial data": "geospatial-analysis",
  mapping: "gis",
  "data collection": "field-data-collection",
  "data quality": "data-cleaning",
  "oee analysis": "data-analysis",
  "outage analysis": "data-analysis",
  "time series": "data-analysis",
  "cooperative accounting": "nonprofit-accounting",
  "member records": "records-management",
  cataloguing: "records-management",
  bylaws: "bylaws-drafting",
  "cooperative bylaws": "bylaws-drafting",
  audit: "internal-audit",
  audits: "internal-audit",
  "supplier audits": "audit-support",
  receipts: "bookkeeping",
  ledgers: "bookkeeping",
  "treasury basics": "bookkeeping",
  "tax basics": "tax-preparation",
  testing: "qa-testing",
  "team practices": "team-building",
  "team leadership": "leadership-coaching",
  "lived experience research": "user-research",
  interviews: "user-research",
  "referral coordination": "project-coordination",
  coordination: "project-coordination",
  "field coordination": "project-coordination",
  volunteers: "volunteer-coordination",
  "volunteer crews": "volunteer-coordination",
  privacy: "privacy-engineering",
  compliance: "regulatory-compliance",
  warehousing: "warehouse-operations",
  performance: "performance-testing",
  etl: "etl-pipelines",
  editing: "copy-editing",
  "arabic and english": "arabic-translation",
  "spanish and portuguese": "spanish-translation",
  "native seed collection": "seed-collection",
  "seed multiplication": "seed-saving",
  "plant breeding": "native-plant-propagation",
  "threat modelling": "threat-modeling",
  "access control": "identity-and-access-management",
  security: "security-auditing",
  reporting: "report-writing",
  refrigeration: "refrigeration-repair",
  "cold rooms": "refrigeration-repair",
  fabrication: "metal-fabrication",
  cad: "autocad",
  risk: "risk-assessment",
  contracts: "contract-drafting",
  "cut and sew": "sewing",
  facilitation: "meeting-facilitation",
  routing: "route-planning",
  evaluation: "program-evaluation",
  "open source": "open-source-community-management",
  phone: "phone-support",
  driving: "shuttle-driving",
  sourcing: "procurement",
  measurement: "impact-measurement",
  policy: "policy-analysis",
};

let cachedSlugs: ReadonlySet<string> | undefined;
let cachedAliases: ReadonlyMap<string, string> | undefined;

function taxonomy() {
  if (!cachedSlugs || !cachedAliases) {
    const nodes = buildSkillTaxonomy().filter((node) => node.tier === "SKILL");
    cachedSlugs = new Set(nodes.map((node) => node.slug));
    cachedAliases = new Map(
      nodes.flatMap((node) =>
        (node.aliases ?? "")
          .split(",")
          .map((alias) => alias.trim())
          .filter(Boolean)
          .map((alias): [string, string] => [alias, node.slug]),
      ),
    );
  }
  return { slugs: cachedSlugs, aliases: cachedAliases };
}

/** The taxonomy slug a scenario skill word stands for, or undefined when it stays free text. */
export function resolveSkillSlug(text: string): string | undefined {
  const lower = text.trim().toLowerCase();
  const { slugs, aliases } = taxonomy();
  const mapped = DEMO_SKILL_SLUGS[lower];
  if (mapped) return mapped;
  const direct = slugifySkill(lower);
  if (slugs.has(direct)) return direct;
  return aliases.get(lower);
}

/** Every slug the explicit table points at (the test proves each exists in the taxonomy). */
export const DEMO_SKILL_TARGETS: readonly string[] = [
  ...new Set(Object.values(DEMO_SKILL_SLUGS)),
];
