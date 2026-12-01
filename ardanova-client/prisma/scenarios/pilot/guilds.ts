// Nine demo guilds. Each owner owns exactly one guild (Guild.ownerId is unique).
import type { GuildSpec } from "./types";

export const GUILDS: readonly GuildSpec[] = [
  {
    key: "native-plant-stewards",
    name: "Native Plant Stewards",
    description:
      "Volunteer and professional crews who collect native seed, run planting days and keep plain records of what survived. Open to anyone who can follow a collection permit and carry a bucket.",
    specialties: [
      "native seed collection",
      "planting crews",
      "survival monitoring",
    ],
    owner: "kiona-whitehorse",
    location: "Flagstaff, AZ",
    foundedDaysAgo: 140,
    members: [
      ["rosalind-achterberg", "ADMIN", 135],
      ["marisol-vance", "MANAGER", 120],
      ["lorenzo-esposito", "MEMBER", 96],
      ["oluwaseun-adebayo", "MEMBER", 74],
      ["imogen-ashworth", "APPRENTICE", 40],
    ],
    updates: [
      [
        58,
        "Autumn seed season wrapped",
        "Crews collected 41 kilograms of seed from 17 permitted sites. Every lot has a site, a date and a collector on its label, and the cleaning shed is finally dry.",
      ],
      [
        12,
        "Winter planting calendar is up",
        "Six planting days between now and March. We cap each crew at twelve so everyone gets a real lesson in how to set a plug, and we log survival at 30 and 90 days.",
      ],
    ],
    reviews: [
      [
        "lorenzo-esposito",
        5,
        "Records were complete and the seed lots were labelled the way an auditor would hope.",
        50,
      ],
      [
        "greta-solheim",
        4,
        "Reliable crews. Scheduling could be quicker, but the survival counts were honest.",
        22,
      ],
    ],
  },
  {
    key: "small-crew-builders",
    name: "Small Crew Builders",
    description:
      "Residential contractors, owner-builders and architects sharing what actually works on small jobs: record keeping, permits, reclaimed materials and how to keep a crew paid on time.",
    specialties: [
      "residential building",
      "owner-builder support",
      "permit preparation",
    ],
    owner: "callum-fraser",
    location: "Glasgow, Scotland",
    foundedDaysAgo: 128,
    members: [
      ["noor-haddad", "ADMIN", 122],
      ["bartholomew-ng", "MANAGER", 100],
      ["svetlana-romero", "MEMBER", 90],
      ["marcus-thorne", "MEMBER", 66],
    ],
    updates: [
      [
        44,
        "Monthly site walk, kitchen extension",
        "Eleven of us walked a half-finished extension and wrote down every place the paper plan and the wall disagreed. The notes are in the guild folder.",
      ],
    ],
    reviews: [
      [
        "rahul-chaudhary",
        5,
        "Answered every dumb question I had as a first-time owner-builder.",
        31,
      ],
    ],
  },
  {
    key: "job-shop-alliance",
    name: "Job Shop Alliance",
    description:
      "Small machine shops, fabricators and cut-and-sew floors that share fixtures, drawings and quality methods. Members publish what they are willing to lend and what they would like to borrow.",
    specialties: [
      "cnc machining",
      "fabrication",
      "quality methods",
      "small-batch textiles",
    ],
    owner: "desmond-oyelaran",
    location: "Cleveland, OH",
    foundedDaysAgo: 118,
    members: [
      ["ingrid-bergstrom", "ADMIN", 110],
      ["mei-ling-zhao", "MANAGER", 80],
      ["tariq-bashir", "MEMBER", 79],
      ["hiroko-sandoval", "MEMBER", 58],
      ["kwame-asante", "MEMBER", 50],
    ],
    updates: [
      [
        33,
        "Fixture library reached 60 entries",
        "Sixty drawings and photos of lendable fixtures, each with the machine it fits and who to ask. Three loans so far, all returned clean.",
      ],
      [
        9,
        "Open shop day on the 14th",
        "Four member shops are open for a morning each. Bring questions, not resumes.",
      ],
    ],
  },
  {
    key: "floor-robotics-collective",
    name: "Floor Robotics Collective",
    description:
      "Engineers and operators working on robots that share space with people and with robots from other makers: planners, inspection crawlers, tray handlers and the rules of the road between them.",
    specialties: [
      "motion planning",
      "inspection robots",
      "greenhouse automation",
    ],
    owner: "lucien-moreau",
    location: "Lyon, France",
    foundedDaysAgo: 104,
    members: [
      ["amara-nwosu", "ADMIN", 98],
      ["pavel-kovalenko", "MANAGER", 55],
      ["freya-halvorsen", "MEMBER", 74],
      ["tomas-herrera", "MEMBER", 90],
      ["kwame-asante", "MEMBER", 49],
    ],
    updates: [
      [
        27,
        "Simulation scenarios published",
        "Twelve intersection scenarios with mixed fleets are now in the shared repository, each with the outcome we expect and the one we got.",
      ],
    ],
  },
  {
    key: "neighborhood-power-guild",
    name: "Neighborhood Power Guild",
    description:
      "Organizers, electricians, engineers and installers who help neighbors own and run shared power equipment: batteries, panels and heat pumps. Safety notes are public.",
    specialties: [
      "community batteries",
      "heat pump installs",
      "outage resilience",
    ],
    owner: "leilani-kahale",
    location: "Honolulu, HI",
    foundedDaysAgo: 112,
    members: [
      ["magnus-eriksen", "ADMIN", 105],
      ["marcus-thorne", "MEMBER", 77],
      ["fatima-zahra-belkadi", "MEMBER", 66],
      ["dmitri-volkov", "MEMBER", 60],
    ],
    updates: [
      [
        38,
        "Safety checklist for shared batteries",
        "We published the install and inspection checklist our members use, including the three things we refuse to sign off on without a second person present.",
      ],
    ],
    reviews: [
      [
        "arjun-venkataraman",
        5,
        "Clear about what they will and will not install.",
        18,
      ],
    ],
  },
  {
    key: "civic-records-guild",
    name: "Civic Records Guild",
    description:
      "Clerks, facilitators and planners making public decisions easier to find, read and check. We write minutes people can search and budgets people can follow.",
    specialties: ["public records", "participatory budgeting", "accessibility"],
    owner: "octavia-mbeki",
    location: "Durban, South Africa",
    foundedDaysAgo: 122,
    members: [
      ["gareth-pryce", "ADMIN", 112],
      ["yasmin-farouk", "MANAGER", 82],
      ["greta-solheim", "MEMBER", 51],
      ["imogen-ashworth", "MEMBER", 45],
    ],
    updates: [
      [
        21,
        "Template for plain-language agendas",
        "A one-page agenda template that puts the decision first and the background second. Two councils are trying it this month.",
      ],
    ],
  },
  {
    key: "open-tools-guild",
    name: "Open Tools Guild",
    description:
      "Maintainers, engineers and writers building small open-source tools for teams that cannot afford large platforms: sync, decision records, contribution credit and plain documentation.",
    specialties: [
      "offline-first sync",
      "developer tooling",
      "documentation",
      "privacy review",
    ],
    owner: "wren-castellanos",
    location: "Mexico City, Mexico",
    foundedDaysAgo: 131,
    members: [
      ["anselm-richter", "ADMIN", 125],
      ["thandiwe-moyo", "MANAGER", 62],
      ["rahul-chaudhary", "MEMBER", 54],
      ["petra-novakova", "MEMBER", 50],
      ["emeka-balogun", "MEMBER", 84],
      ["colette-beaumont", "MEMBER", 56],
      ["jonas-brandt", "MEMBER", 98],
    ],
    updates: [
      [
        47,
        "Release notes habit",
        "Every guild project now ships release notes written for the person upgrading, not the person who wrote the code. Colette reviews the first draft.",
      ],
      [
        15,
        "Review rota for security questions",
        "Jonas and two volunteers will answer privacy and access-control questions within a week. Ask in the guild thread, not in a private message.",
      ],
    ],
    reviews: [
      [
        "octavia-mbeki",
        5,
        "They turned a pile of our scanned minutes into something a resident can search.",
        40,
      ],
    ],
  },
  {
    key: "care-design-circle",
    name: "Care Design Circle",
    description:
      "Patients, nurses, coordinators and data managers designing small tools for clinics together. Patients are co-designers with a say in what gets built, never study subjects.",
    specialties: ["co-design", "care coordination", "clinical data privacy"],
    owner: "miriam-abelard",
    location: "Chicago, IL",
    foundedDaysAgo: 109,
    members: [
      ["ezra-lindholm", "ADMIN", 100],
      ["noelle-ferreira", "MANAGER", 67],
      ["chidi-okeke", "MEMBER", 58],
      ["abena-owusu", "MEMBER", 70],
      ["beatrix-lundqvist", "MEMBER", 48],
    ],
    updates: [
      [
        31,
        "Co-design sessions are paid in full",
        "Everyone who joins a design session is paid for their time at the same rate, whether they bring a clinical title or a lived one.",
      ],
    ],
  },
  {
    key: "last-mile-network",
    name: "Last Mile Network",
    description:
      "Dispatchers, drivers, warehouse leads and cold-chain technicians who move small loads: plants, patients and pallets. We share routes, handoff checklists and what broke.",
    specialties: [
      "rural dispatch",
      "volunteer drivers",
      "cold chain",
      "pallet reuse",
    ],
    owner: "ayasha-redcloud",
    location: "Albuquerque, NM",
    foundedDaysAgo: 115,
    members: [
      ["santiago-bermudez", "ADMIN", 108],
      ["henrik-solberg", "MANAGER", 72],
      ["priyanka-deshmukh", "MEMBER", 78],
      ["rebecca-tillman", "MEMBER", 64],
    ],
    updates: [
      [
        36,
        "Handoff checklist v2",
        "The new checklist asks for a photo at every handoff and a name for whoever signs. Late deliveries dropped on the two routes that adopted it.",
      ],
    ],
  },
];
