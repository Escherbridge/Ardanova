// Source of truth for the seeded skill taxonomy (Category > Specialty > Skill).
// The migration's seed block is generated from this file; see prisma/skills/AGENTS.md.

export type SkillTier = "CATEGORY" | "SPECIALTY" | "SKILL";

export interface SkillNodeSeed {
  slug: string;
  label: string;
  tier: SkillTier;
  parentSlug: string | null;
  sortOrder: number;
  /** Extra search words ("js" finds JavaScript); comma separated, lower case. */
  aliases: string | null;
}

/** Slug rule shared with the .NET SkillSlug.From; keep the two in step. */
export function slugifySkill(label: string): string {
  const spelled = label
    .toLowerCase()
    .replace(/&/g, " and ")
    .replace(/\+/g, " plus ")
    .replace(/#/g, " sharp ");
  return spelled
    .replace(/[^\p{L}\p{N}]+/gu, "-")
    .replace(/^-+|-+$/g, "")
    .slice(0, 80)
    .replace(/-+$/g, "");
}

type SpecialtyDef = [specialty: string, skills: string];
type CategoryDef = [category: string, specialties: SpecialtyDef[]];

// "Label|alias|alias" gives a skill search aliases.
const CATEGORIES: CategoryDef[] = [
  [
    "Web, Mobile & Software Development",
    [
      [
        "Web Development",
        "HTML|html5; CSS|css3; JavaScript|js; TypeScript|ts; React|reactjs; Next.js|nextjs; Vue.js|vue; Angular; Svelte; Node.js|node; Express; Django; Flask; Ruby on Rails|rails; Laravel; PHP; WordPress; Shopify; Webflow; Tailwind CSS|tailwind; GraphQL; REST API Design|rest",
      ],
      [
        "Mobile Development",
        "iOS Development|ios; Android Development|android; Swift; Kotlin; React Native; Flutter; Dart; Objective-C; Mobile UI Implementation; App Store Release",
      ],
      [
        "Backend & Systems",
        "C#|csharp; .NET|dotnet; Java; Spring Boot; Go|golang; Rust; Python; Ruby; Scala; Elixir; C; C++|cpp; Microservices; WebSockets; API Integration; Payment Integration",
      ],
      [
        "Game Development",
        "Unity; Unreal Engine; Godot; Game Design; Gameplay Programming; Shader Programming; Game Physics",
      ],
      [
        "Software Quality & Testing",
        "Unit Testing; End-to-End Testing; Test Automation; QA Testing; Playwright; Cypress; Performance Testing; Accessibility Testing; Code Review",
      ],
      [
        "Product & Project Delivery",
        "Product Management; Scrum; Agile Coaching; Technical Writing; Software Architecture; Technical Project Management; Requirements Analysis",
      ],
      [
        "Blockchain & Web3",
        "Smart Contracts; Solidity; Algorand; Tokenomics; Wallet Integration; Blockchain Architecture",
      ],
    ],
  ],
  [
    "IT, Networking & Security",
    [
      [
        "DevOps & Cloud",
        "AWS; Microsoft Azure|azure; Google Cloud|gcp; Docker; Kubernetes|k8s; Terraform; CI/CD; GitHub Actions; Linux Administration|linux; Site Reliability Engineering|sre; Monitoring & Observability",
      ],
      [
        "Database Administration",
        "PostgreSQL|postgres; MySQL; SQL Server; MongoDB; Redis; Database Design; Query Optimization; Backup & Recovery",
      ],
      [
        "Network Administration",
        "Network Design; Cisco Networking|cisco; Wireless Networks|wifi; Firewall Configuration; VPN Setup; DNS Management; Network Troubleshooting",
      ],
      [
        "Cybersecurity",
        "Penetration Testing|pentest; Security Auditing; Incident Response; Threat Modeling; Identity & Access Management|iam; Application Security|appsec; Security Awareness Training; Privacy Engineering",
      ],
      [
        "IT Support",
        "Help Desk Support; Desktop Support; Windows Administration; macOS Administration; Microsoft 365 Administration; Hardware Repair; Device Setup",
      ],
      [
        "Enterprise Systems",
        "ERP Implementation; CRM Administration; Salesforce; SAP; Odoo; Systems Integration; Process Automation",
      ],
    ],
  ],
  [
    "AI Services",
    [
      [
        "Machine Learning Engineering",
        "Machine Learning|ml; Deep Learning; PyTorch; TensorFlow; Scikit-learn; Model Training; Model Evaluation; Computer Vision; Natural Language Processing|nlp; Recommendation Systems; Reinforcement Learning",
      ],
      [
        "Generative AI & LLMs",
        "Prompt Engineering; LLM Application Development|llm; Retrieval-Augmented Generation|rag; Fine-Tuning; AI Agents; AI Chatbot Development|chatbot; Image Generation; Voice & Speech AI",
      ],
      [
        "MLOps & AI Infrastructure",
        "MLOps; Model Deployment; Vector Databases; Feature Stores; GPU Infrastructure; AI Evaluation Pipelines",
      ],
      [
        "AI Data Services",
        "Data Labeling; Data Annotation; Dataset Curation; AI Content Review; Synthetic Data",
      ],
      [
        "AI Strategy & Ethics",
        "AI Strategy; AI Policy & Governance; Responsible AI; AI Training for Teams; AI Workflow Automation",
      ],
    ],
  ],
  [
    "Data Science & Analytics",
    [
      [
        "Analysis & Reporting",
        "Data Analysis; Excel|spreadsheets; Google Sheets; Statistical Analysis; A/B Testing; Survey Analysis; Forecasting; Data Cleaning",
      ],
      [
        "Data Visualization & BI",
        "Tableau; Power BI; Looker; Dashboard Design; Data Storytelling; D3.js; Metabase",
      ],
      [
        "Data Engineering",
        "SQL; ETL Pipelines; Apache Spark|spark; Airflow; dbt; Data Warehousing; Snowflake; BigQuery; Kafka; Data Modeling",
      ],
      [
        "Statistics & Research Methods",
        "R; Statistical Modeling; Bayesian Statistics; Experimental Design; Econometrics; SPSS; Stata; Geospatial Analysis; GIS|qgis",
      ],
      [
        "Web Scraping & Data Collection",
        "Web Scraping; Data Entry Automation; Open Data Publishing; Field Data Collection; Sensor Data Logging",
      ],
    ],
  ],
  [
    "Design & Creative",
    [
      [
        "UX & Product Design",
        "UX Design|ux; UI Design|ui; User Research; Wireframing; Prototyping; Figma; Design Systems; Usability Testing; Interaction Design; Information Architecture",
      ],
      [
        "Graphic Design",
        "Logo Design; Brand Identity; Adobe Photoshop|photoshop; Adobe Illustrator|illustrator; Adobe InDesign|indesign; Packaging Design; Poster Design; Infographic Design; Presentation Design; Print Design",
      ],
      [
        "Illustration & Art",
        "Digital Illustration; Character Design; Concept Art; Comics & Graphic Novels; Pixel Art; Technical Illustration; Mural Painting; Portrait Drawing",
      ],
      [
        "3D & Animation",
        "3D Modeling; Blender; 3D Rendering; Motion Graphics; 2D Animation; Character Rigging; After Effects; CAD Visualization",
      ],
      [
        "Photography",
        "Portrait Photography; Product Photography; Event Photography; Photo Editing; Drone Photography; Documentary Photography",
      ],
      [
        "Fashion, Interior & Spatial Design",
        "Interior Design; Fashion Design; Pattern Making; Exhibition Design; Landscape Design; Set Design",
      ],
    ],
  ],
  [
    "Video, Audio & Music",
    [
      [
        "Video Production",
        "Video Editing; Videography; Premiere Pro; DaVinci Resolve; Color Grading; Subtitling & Captioning; Documentary Filmmaking; Live Stream Production",
      ],
      [
        "Audio Production",
        "Podcast Production; Audio Editing; Sound Design; Audio Mixing; Audio Mastering; Voice Over",
      ],
      [
        "Music",
        "Music Composition; Songwriting; Music Production; Instrument Performance; Music Teaching; Choir Direction",
      ],
      [
        "Performance & Live Events",
        "Event Production; Stage Management; Lighting Design; Sound Engineering; Public Speaking; Emceeing",
      ],
    ],
  ],
  [
    "Sales & Marketing",
    [
      [
        "Digital Marketing",
        "SEO|search engine optimization; Google Ads; Facebook Ads; Email Marketing; Marketing Automation; Conversion Optimization; Marketing Analytics; Affiliate Marketing; Growth Marketing",
      ],
      [
        "Social Media",
        "Social Media Management; Community Management; Influencer Outreach; Instagram Marketing; LinkedIn Marketing; TikTok Content; YouTube Channel Growth",
      ],
      [
        "Brand & Strategy",
        "Brand Strategy; Market Research; Competitive Analysis; Go-to-Market Strategy; Positioning & Messaging; Public Relations|pr; Crisis Communications",
      ],
      [
        "Sales",
        "Lead Generation; Cold Outreach; B2B Sales; Account Management; Sales Funnel Design; CRM Setup; Negotiation; Proposal Writing; Fundraising Sales",
      ],
      [
        "Content Marketing",
        "Content Strategy; Blog Management; Newsletter Management; Case Study Production; Video Marketing; Landing Page Optimization",
      ],
    ],
  ],
  [
    "Writing & Translation",
    [
      [
        "Content Writing",
        "Blog Writing; Article Writing; Copywriting; Ghostwriting; Newsletter Writing; Product Descriptions; Web Content Writing; Script Writing",
      ],
      [
        "Technical & Professional Writing",
        "Technical Documentation; API Documentation; White Papers; Case Studies; Business Plans; Resume Writing; Report Writing; Instructional Writing",
      ],
      [
        "Creative Writing",
        "Fiction Writing; Poetry; Screenwriting; Storytelling; Memoir Writing; Children's Books; Songwriting Lyrics",
      ],
      [
        "Editing & Proofreading",
        "Proofreading; Copy Editing; Developmental Editing; Fact Checking; Style Guide Development; Manuscript Review",
      ],
      [
        "Translation & Localization",
        "Arabic Translation; Spanish Translation; French Translation; German Translation; Chinese Translation; Portuguese Translation; Hindi Translation; Swahili Translation; Sign Language Interpretation; Localization; Transcription; Subtitle Translation; Interpreting",
      ],
    ],
  ],
  [
    "Admin & Customer Support",
    [
      [
        "Virtual Assistance",
        "Virtual Assistant; Calendar Management; Email Management; Travel Planning; Research Assistance; Personal Assistance; Document Preparation",
      ],
      [
        "Data Entry & Records",
        "Data Entry; Document Digitization; Records Management; Database Maintenance; Spreadsheet Cleanup; Archiving",
      ],
      [
        "Customer Support",
        "Customer Service; Live Chat Support; Phone Support; Ticket Management; Zendesk; Support Knowledge Base; Technical Support",
      ],
      [
        "Project & Office Coordination",
        "Project Coordination; Office Management; Meeting Coordination; Minute Taking; Vendor Coordination; Event Logistics; Volunteer Scheduling",
      ],
      [
        "Community Support",
        "Member Onboarding; Moderation; Helpline Operation; Peer Support Facilitation; Multilingual Support",
      ],
    ],
  ],
  [
    "Finance & Accounting",
    [
      [
        "Accounting & Bookkeeping",
        "Bookkeeping; QuickBooks; Xero; Accounts Payable; Accounts Receivable; Payroll Processing; Financial Reporting; Bank Reconciliation; Nonprofit Accounting",
      ],
      [
        "Tax",
        "Tax Preparation; Tax Planning; Sales Tax & VAT; Zakat Calculation; Cooperative Taxation; Audit Support",
      ],
      [
        "Financial Analysis & Modeling",
        "Financial Modeling; Budgeting; Financial Forecasting; Valuation; Cash Flow Management; Unit Economics; Investment Analysis; Cost Accounting",
      ],
      [
        "Fundraising & Funding",
        "Crowdfunding Campaigns; Investor Relations; Pitch Deck Preparation; Grant Budgeting; Community Finance; Microfinance",
      ],
      [
        "Compliance & Audit",
        "Internal Audit; Financial Compliance; Anti-Money-Laundering|aml; Know Your Customer|kyc; Risk Assessment",
      ],
    ],
  ],
  [
    "Legal",
    [
      [
        "Business & Corporate Law",
        "Contract Drafting; Contract Review; Business Formation; Cooperative Law; Mergers & Acquisitions; Corporate Governance; Employment Law; Terms of Service Drafting",
      ],
      [
        "Intellectual Property",
        "Trademark Law; Copyright Law; Patent Drafting; Open Source Licensing; Licensing Agreements",
      ],
      [
        "Compliance & Privacy",
        "Data Protection Law|gdpr; Regulatory Compliance; Securities Compliance; Privacy Policy Drafting; Export Controls",
      ],
      [
        "Property & Land Law",
        "Real Estate Law; Land Tenure; Zoning & Permitting; Easements & Conservation Law; Lease Drafting",
      ],
      [
        "Community & Public-Interest Law",
        "Immigration Law; Tenant Rights; Civil Rights Law; Mediation; Legal Aid; Paralegal Services",
      ],
    ],
  ],
  [
    "HR & Training",
    [
      [
        "Recruiting & Talent",
        "Recruiting; Talent Sourcing; Interview Design; Candidate Screening; Employer Branding; Volunteer Recruitment",
      ],
      [
        "HR Operations",
        "HR Administration; Benefits Administration; Performance Management; Compensation Design; HR Policy Writing; Conflict Resolution",
      ],
      [
        "Training & Development",
        "Corporate Training; Workshop Facilitation; Leadership Coaching; Career Coaching; Curriculum for Adults; Mentoring; Onboarding Program Design",
      ],
      [
        "Organizational Development",
        "Organizational Design; Team Building; Culture Development; Change Management; Diversity & Inclusion; Cooperative Membership Development",
      ],
    ],
  ],
  [
    "Engineering & Architecture",
    [
      [
        "Architecture & Building Design",
        "Architectural Design; Architectural Drafting; Building Information Modeling|bim; Revit; Sustainable Building Design; Passive House Design; Building Code Review; Floor Planning",
      ],
      [
        "Civil & Structural Engineering",
        "Civil Engineering; Structural Engineering; Geotechnical Engineering; Surveying; Stormwater Design; Road & Bridge Design; Construction Estimating",
      ],
      [
        "Mechanical & Product Engineering",
        "Mechanical Engineering; SolidWorks; AutoCAD; Fusion 360; Product Design Engineering; Finite Element Analysis; 3D Printing; Prototyping & Fabrication; CNC Programming",
      ],
      [
        "Electrical & Electronics",
        "Electrical Engineering; Circuit Design; PCB Design; Embedded Systems; Arduino; Raspberry Pi; PLC Programming; Power Systems; Robotics",
      ],
      [
        "Energy & Environmental Engineering",
        "Solar Design; Wind Energy; Battery Storage; Energy Auditing; Microgrid Design; Water Treatment Design; Chemical Engineering; Environmental Engineering",
      ],
      [
        "Industrial & Process Engineering",
        "Industrial Engineering; Process Optimization; Lean Manufacturing; Quality Control; Supply Chain Engineering; Safety Engineering",
      ],
    ],
  ],
  [
    "Community & Organizing",
    [
      [
        "Community Organizing",
        "Door-to-Door Outreach; Coalition Building; Campaign Planning; Tenant Organizing; Neighborhood Association Support; Base Building; Mutual Aid Coordination",
      ],
      [
        "Community Engagement",
        "Public Engagement; Participatory Design; Community Listening; Asset Mapping; Stakeholder Mapping; Cultural Brokering",
      ],
      [
        "Volunteer Management",
        "Volunteer Coordination; Volunteer Training; Event Volunteering; Disaster Response Volunteering; Youth Program Volunteering",
      ],
      [
        "Advocacy & Campaigns",
        "Advocacy Strategy; Petition Drives; Voter Engagement; Media Advocacy; Storytelling for Change; Lobbying",
      ],
      [
        "Community Spaces & Events",
        "Community Event Planning; Market Organizing; Festival Coordination; Space Programming; Hospitality; Food Distribution",
      ],
    ],
  ],
  [
    "Land, Ecology & Restoration",
    [
      [
        "Land Stewardship",
        "Land Management; Conservation Planning; Land Trust Administration; Forest Management; Trail Building; Invasive Species Control; Fire Mitigation; Wildlife Habitat Management",
      ],
      [
        "Ecological Restoration",
        "Native Plant Propagation; Wetland Restoration; Riparian Restoration; Reforestation; Soil Remediation; Erosion Control; Rewilding; Seed Collection",
      ],
      [
        "Ecology & Environmental Science",
        "Ecological Survey; Bird Surveying; Water Quality Testing; Soil Testing; Environmental Impact Assessment; Biodiversity Monitoring; Climate Adaptation Planning; Carbon Accounting",
      ],
      [
        "Permaculture & Regenerative Design",
        "Permaculture Design; Keyline Design; Agroforestry; Rainwater Harvesting; Food Forest Design; Natural Building Materials",
      ],
      [
        "Waste, Water & Circular Systems",
        "Composting; Recycling Programs; Greywater Systems; Waste Reduction Planning; Repair Cafe Organizing; Upcycling",
      ],
    ],
  ],
  [
    "Agriculture & Food Systems",
    [
      [
        "Crop Production",
        "Vegetable Production; Orchard Management; Greenhouse Management; Seed Saving; Organic Certification; Irrigation Design; Hydroponics; Beekeeping",
      ],
      [
        "Livestock & Animal Husbandry",
        "Animal Husbandry; Poultry Keeping; Dairy Farming; Pasture Management; Aquaculture; Veterinary Assistance",
      ],
      [
        "Regenerative & Sustainable Farming",
        "Regenerative Agriculture; No-Till Farming; Cover Cropping; Integrated Pest Management; Soil Health Building; Farm Planning",
      ],
      [
        "Food Processing & Culinary",
        "Cooking; Baking; Food Safety; Canning & Preserving; Commercial Kitchen Management; Fermentation; Menu Development; Catering",
      ],
      [
        "Food Systems & Distribution",
        "Farmers Market Operation; Food Hub Management; Community Supported Agriculture; Food Hub Logistics; Food Security Programming; Farm-to-School Programs",
      ],
    ],
  ],
  [
    "Construction & Skilled Trades",
    [
      [
        "Carpentry & Framing",
        "Carpentry; Framing; Finish Carpentry; Cabinetmaking; Roofing; Timber Framing; Deck Building; Scaffolding",
      ],
      [
        "Electrical Trades",
        "Residential Wiring; Commercial Wiring; Solar Installation; Electrical Troubleshooting; Lighting Installation; EV Charger Installation",
      ],
      [
        "Plumbing & HVAC",
        "Plumbing; Pipefitting; HVAC Installation; Heat Pump Installation; Gas Fitting; Water Heater Service; Refrigeration Repair",
      ],
      [
        "Masonry, Concrete & Earthworks",
        "Masonry; Bricklaying; Concrete Finishing; Tiling; Stonework; Excavation; Earthen Building|cob; Rammed Earth",
      ],
      [
        "Finishing & Renovation",
        "Painting; Drywall; Plastering; Flooring Installation; Insulation; Weatherization; Home Repair; Demolition & Salvage",
      ],
      [
        "Welding & Metalwork",
        "Welding; Metal Fabrication; Machining; Blacksmithing; Sheet Metal Work",
      ],
      [
        "Site Management & Safety",
        "Construction Management; Site Supervision; Occupational Safety; Heavy Equipment Operation; Blueprint Reading; Building Inspection",
      ],
    ],
  ],
  [
    "Education & Teaching",
    [
      [
        "Academic Tutoring",
        "Math Tutoring; Science Tutoring; Reading & Literacy Tutoring; Test Preparation; Homework Help; Language Tutoring; Programming Instruction",
      ],
      [
        "Curriculum & Course Design",
        "Curriculum Development; Instructional Design; Course Creation; Learning Assessment Design; E-Learning Development; Lesson Planning",
      ],
      [
        "Early Childhood & Youth Education",
        "Early Childhood Education; Youth Mentoring; After-School Programs; Special Education Support; Montessori Methods; Outdoor Education",
      ],
      [
        "Adult & Vocational Education",
        "Adult Literacy; English as a Second Language|esl; Vocational Training; Apprenticeship Coordination; Digital Literacy Teaching; Financial Literacy Teaching",
      ],
      [
        "Learning Facilitation",
        "Workshop Teaching; Peer Learning Facilitation; Study Circle Facilitation; Museum Education; Skill-Share Hosting",
      ],
    ],
  ],
  [
    "Health & Care Work",
    [
      [
        "Clinical & Allied Health",
        "Nursing; First Aid & CPR; Physical Therapy; Occupational Therapy; Nutrition Counseling; Pharmacy Support; Medical Interpretation; Paramedic Care",
      ],
      [
        "Mental Health & Wellbeing",
        "Counseling; Peer Support; Trauma-Informed Care; Crisis Response; Mindfulness Teaching; Grief Support",
      ],
      [
        "Home & Personal Care",
        "Elder Care; Home Health Aide; Disability Support; Childcare; Respite Care; Doula Support; Hospice Support",
      ],
      [
        "Public Health",
        "Community Health Work; Health Education; Epidemiology; Vaccination Outreach; Harm Reduction; Health Program Evaluation; Environmental Health",
      ],
      [
        "Fitness & Movement",
        "Personal Training; Yoga Instruction; Physical Education; Sports Coaching; Adaptive Fitness",
      ],
    ],
  ],
  [
    "Governance & Facilitation",
    [
      [
        "Facilitation",
        "Meeting Facilitation; Consensus Decision-Making; Sociocracy; Holacracy; Participatory Budgeting; Dynamic Governance; Group Process Design",
      ],
      [
        "Conflict & Mediation",
        "Mediation Practice; Restorative Justice; Conflict Transformation; Nonviolent Communication; Negotiation Support",
      ],
      [
        "Cooperative & DAO Governance",
        "Cooperative Governance; Bylaws Drafting; Board Development; Voting Systems; DAO Governance; Member Assembly Design",
      ],
      [
        "Planning & Strategy",
        "Strategic Planning; Theory of Change; Logic Model Design; Impact Measurement; Scenario Planning; Retreat Design",
      ],
    ],
  ],
  [
    "Research & Academia",
    [
      [
        "Research Methods",
        "Literature Review; Qualitative Research; Quantitative Research; Interview Research; Community-Based Participatory Research; Systematic Review; Ethnography",
      ],
      [
        "Natural & Physical Sciences",
        "Biology; Chemistry; Physics; Earth Science; Lab Techniques; Field Research; Materials Science",
      ],
      [
        "Social Sciences & Humanities",
        "Economics Research; Sociology; Anthropology; Psychology Research; History Research; Archival Research; Linguistics",
      ],
      [
        "Scholarly Communication",
        "Academic Writing; Peer Review; Grant-Funded Research Reporting; Citation Management; Conference Presentation; Open Access Publishing",
      ],
    ],
  ],
  [
    "Policy & Public Sector",
    [
      [
        "Policy Research & Analysis",
        "Policy Analysis; Policy Drafting; Regulatory Analysis; Legislative Tracking; Budget Analysis; Cost-Benefit Analysis; Program Evaluation",
      ],
      [
        "Local Government & Planning",
        "Urban Planning; Land Use Planning; Zoning Reform; Transportation Planning; Public Records Requests; Municipal Budgeting; Housing Policy",
      ],
      [
        "Public Administration",
        "Grant Compliance; Public Procurement; Emergency Management; Civic Technology; Government Relations; Ordinance Drafting",
      ],
    ],
  ],
  [
    "Open Source & Maintenance",
    [
      [
        "Project Maintenance",
        "Issue Triage; Pull Request Review; Release Management; Dependency Management; Security Patching; Changelog Writing; Roadmap Planning",
      ],
      [
        "Community & Contributors",
        "Contributor Onboarding; Code of Conduct Enforcement; Open Source Community Management; Developer Relations; Mentoring Contributors; Bounty Management",
      ],
      [
        "Open Source Documentation",
        "README Writing; Tutorial Writing; Documentation Sites; Translation of Documentation; Example Projects",
      ],
      [
        "Open Hardware & Commons",
        "Open Hardware Design; Creative Commons Licensing; Open Data Stewardship; Wiki Stewardship; Digital Preservation",
      ],
    ],
  ],
  [
    "Nonprofit & Grants",
    [
      [
        "Grant Writing & Funding",
        "Grant Writing; Grant Research; Grant Reporting; Foundation Relations; Donor Cultivation; Sponsorship Development; Major Gifts",
      ],
      [
        "Nonprofit Operations",
        "Nonprofit Management; Board Governance; Program Management; Monitoring & Evaluation|m&e; Volunteer Program Management; 501(c)(3) Compliance; Impact Reporting",
      ],
      [
        "Fundraising Campaigns",
        "Fundraising Events; Peer-to-Peer Fundraising; Donor Database Management; Giving Day Campaigns; Membership Drives",
      ],
      [
        "Social Enterprise",
        "Social Enterprise Planning; Impact Investing; Cooperative Business Planning; Community Wealth Building; Social Return Measurement",
      ],
    ],
  ],
  [
    "Crafts & Manufacturing",
    [
      [
        "Woodworking & Furniture",
        "Woodworking; Furniture Making; Wood Turning; Wood Finishing; Luthiery; Boatbuilding",
      ],
      [
        "Textiles & Fashion Making",
        "Sewing; Tailoring; Knitting; Weaving; Quilting; Leatherwork; Dyeing; Upholstery",
      ],
      [
        "Ceramics, Glass & Jewelry",
        "Pottery; Glassblowing; Jewelry Making; Stained Glass; Enameling; Candle & Soap Making",
      ],
      [
        "Small-Batch Manufacturing",
        "Product Assembly; Injection Molding; Laser Cutting; Packaging Production; Quality Inspection; Maker Space Operation; Repair & Refurbishing",
      ],
      [
        "Traditional & Heritage Crafts",
        "Basketry; Blacksmithing Heritage Crafts; Stonecarving; Bookbinding; Printmaking; Natural Dyeing; Heritage Skills Teaching",
      ],
    ],
  ],
  [
    "Logistics & Transportation",
    [
      [
        "Supply Chain & Inventory",
        "Supply Chain Planning; Inventory Management; Procurement; Warehouse Operations; Demand Planning; Vendor Management",
      ],
      [
        "Freight & Delivery",
        "Last-Mile Delivery; Freight Coordination; Route Planning; Fleet Management; Cargo Handling; Cold Chain Logistics",
      ],
      [
        "Driving & Vehicle Operation",
        "Commercial Driving; Bicycle Courier; Shuttle Driving; Forklift Operation; Vehicle Maintenance; Electric Vehicle Servicing",
      ],
      [
        "Mobility & Transit",
        "Ride Share Coordination; Transit Planning; Bike Repair; Accessibility Transport; Community Shuttle Operation",
      ],
      [
        "Import, Export & Customs",
        "Customs Brokerage; Import Compliance; Trade Documentation; International Shipping",
      ],
    ],
  ],
];

/** Split "Label|alias|alias" into the label and its lower-case alias list. */
function parseSkillEntry(entry: string): {
  label: string;
  aliases: string | null;
} {
  const [label, ...aliases] = entry.split("|").map((part) => part.trim());
  const lowered = aliases.filter(Boolean).map((alias) => alias.toLowerCase());
  return { label: label!, aliases: lowered.length ? lowered.join(",") : null };
}

/** Every seeded node, parents before children; deterministic so the SQL block is stable. */
export function buildSkillTaxonomy(): SkillNodeSeed[] {
  const nodes: SkillNodeSeed[] = [];
  const seen = new Map<string, string>();
  const add = (node: SkillNodeSeed) => {
    const clash = seen.get(node.slug);
    if (clash) {
      throw new Error(
        `Skill slug "${node.slug}" is used by "${clash}" and "${node.label}"`,
      );
    }
    seen.set(node.slug, node.label);
    nodes.push(node);
  };

  CATEGORIES.forEach(([category, specialties], categoryIndex) => {
    const categorySlug = slugifySkill(category);
    add({
      slug: categorySlug,
      label: category,
      tier: "CATEGORY",
      parentSlug: null,
      sortOrder: (categoryIndex + 1) * 10,
      aliases: null,
    });
    specialties.forEach(([specialty, skills], specialtyIndex) => {
      const specialtySlug = slugifySkill(specialty);
      add({
        slug: specialtySlug,
        label: specialty,
        tier: "SPECIALTY",
        parentSlug: categorySlug,
        sortOrder: (specialtyIndex + 1) * 10,
        aliases: null,
      });
      skills
        .split(";")
        .map((entry) => entry.trim())
        .filter(Boolean)
        .forEach((entry, skillIndex) => {
          const { label, aliases } = parseSkillEntry(entry);
          add({
            slug: slugifySkill(label),
            label,
            tier: "SKILL",
            parentSlug: specialtySlug,
            sortOrder: (skillIndex + 1) * 10,
            aliases,
          });
        });
    });
  });
  return nodes;
}

const sqlText = (value: string | null) =>
  value === null ? "NULL" : `'${value.replace(/'/g, "''")}'`;

/** The idempotent seed statements embedded in the migration (between the SEED markers). */
export function buildSkillSeedSql(): string {
  const rows = buildSkillTaxonomy().map(
    (node) =>
      `  (${sqlText(node.slug)}, ${sqlText(node.label)}, '${node.tier}', ${sqlText(node.parentSlug)}, ${node.sortOrder}, ${sqlText(node.aliases)})`,
  );
  // One INSERT per tier: a child resolves its parent by slug, and a statement cannot see its own inserts.
  const insertTier = (tier: SkillTier) =>
    [
      `INSERT INTO "SkillNode" ("id", "slug", "label", "tier", "parentId", "sortOrder", "aliases", "status", "updatedAt")`,
      `SELECT 'skill_' || seed.slug, seed.slug, seed.label, seed.tier::"SkillTier", parent.id, seed.sort_order, seed.aliases, 'CURATED'::"SkillStatus", CURRENT_TIMESTAMP`,
      `FROM "_skill_seed" seed LEFT JOIN "SkillNode" parent ON parent.slug = seed.parent_slug`,
      `WHERE seed.tier = '${tier}'`,
      `ON CONFLICT ("slug") DO NOTHING;`,
    ].join("\n");
  return [
    `CREATE TEMP TABLE "_skill_seed" AS SELECT * FROM (VALUES`,
    rows.join(",\n"),
    `) AS seed(slug, label, tier, parent_slug, sort_order, aliases);`,
    insertTier("CATEGORY"),
    insertTier("SPECIALTY"),
    insertTier("SKILL"),
    `DROP TABLE "_skill_seed";`,
  ].join("\n");
}
