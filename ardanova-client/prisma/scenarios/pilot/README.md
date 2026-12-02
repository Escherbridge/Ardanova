# PrimusNeo pilot scenario

A demo world for ArdaNova: 30 projects across PrimusNeo's ten industries, with the people, guilds, tasks, job posts, events, proposals, shop items and field notes around them. Everything is invented, marked as demo data, removable by one command and inert to every money worker.

## Industries and where they come from

Fetched with a plain GET (generic user agent, no project or personal details) on 2026-12-01:

- `https://primusneo.com/industries` ("Ten industries · one coordination layer") lists the ten used here.
- `https://primusneo.com/` and `https://primusneo.com/solutions` describe the stack (AMP, NEOS, AZOA, Fractal Engine, Elevate Impact) and the cross-cutting solution areas (real estate, supply chain, public governance, cooperatives, impact investing, developer ecosystems); those shaped the project problems, not the list.
- Repo: `src/components/brand/escherbridge-projects.tsx` (PlantGeo, "a 3D map for planning a site"; Aevani, "a marketplace for growing tools"), `src/app/page.tsx` ("Part of the PrimusNeo stack"), `src/app/notes/articles.tsx` (links to the lab). The site footer calls them "PlantGeo, a 3D geospatial platform" and "Aevani, for growers and makers". The plant focus of both comes from the pilot brief, so the scenario writes them as plant-focused products of the stack, in plain terms. The site also says ArdaNova is "a designed consumer, not a live deployment", which is why every funding figure here is labelled demo data.

| Industry tag (`Tag.slug`) | PrimusNeo industry                      | `Project.categories` code | Projects |
| ------------------------- | --------------------------------------- | ------------------------- | -------- |
| `construction`            | Construction and built environment      | `CONSTRUCTION`            | 3        |
| `manufacturing`           | Manufacturing and industrial production | `MANUFACTURING`           | 3        |
| `agriculture-food`        | Agriculture and food systems            | `AGRICULTURE`             | 3        |
| `robotics`                | Robotics and autonomous systems         | `ROBOTICS`                | 3        |
| `energy-utilities`        | Energy and utilities                    | `ENERGY`                  | 3        |
| `public-sector`           | Governance and public sector            | `CIVIC`                   | 3        |
| `finance`                 | Finance and investing                   | `FINANCE`                 | 3        |
| `software`                | Technology and software                 | `TECHNOLOGY`              | 3        |
| `health-life-sciences`    | Healthcare and life sciences            | `HEALTHCARE`              | 3        |
| `logistics-mobility`      | Logistics and mobility                  | `TRANSPORT_LOGISTICS`     | 3        |

Stages: 5 ideas, 9 building, 7 piloting, 4 funded, 5 shipped.

## PlantGeo and Aevani

- **PlantGeo** (geospatial plant and land intelligence): `plantgeo-regional-atlas` (agriculture: a plant atlas of seven Central Texas counties built from reviewed field records) and `plantgeo-restoration-planner` (public sector: parcel restoration plans and survival logging for conservation districts). Shop: county dataset extract, site plant list, field cards, plan review session.
- **Aevani** (plant commerce for growers, nurseries and buyers): `aevani-grower-marketplace` (agriculture: stock-true listings with dated photos) and `aevani-plant-dispatch` (logistics: hub-to-door runs for live plants). Shop: grower setup session, photo kit, label roll, hub run.

## What it writes

Counts for one run (also printed by `seed:pilot`): users 58, user skills 219, guilds 9 (members 52, updates 12, reviews 5), projects 30 (tags 171, members 153, milestones 139, tasks 256, updates 84, sample funding configs 28, job posts 44), events 11 (attendances 82), proposals 9 (votes 32), shop items 17, member field notes 37 (likes 109), follows: member 367, project 316, guild 116. Places 151 (58 member home areas, 22 project, 29 task, 27 opportunity, 9 guild, 6 event are filled on the hosts above; one per host) and up to 83 opportunity skill links (fewer when a word has no taxonomy node). In total 2,590 rows. Run the feed projector over them and 559 cards appear (see below).

Projects have a specific problem, audience, approach, measurable outcomes, a stage, 3 to 6 milestones (some completed), 6 to 15 tasks in open, claimed, in review and completed states with estimates and skills, 1 to 3 job posts, 2 to 5 updates in a plain voice, and members with roles. Members join over roughly the last 90 days; every timestamp sits inside that window or in the upcoming events.

## Places, work mode, skills

- **Work mode and place** (`geo.ts`): projects are 8 remote, 11 hybrid, 11 on-site across 17 real cities (`PROJECT_GEO`). On-site and hybrid projects carry a `Place`; their site-kind tasks (maintenance, testing, other) share the mode, desk tasks stay remote. Opportunities: remote stays remote, "Remote with ..." is hybrid, the rest are on-site at the city their location names (else the project's). Guilds alternate on-site and hybrid at their city. Events with a venue get a `placeId` labelled with the venue text; online events get none. One `Place` row per host (`pilot-place-<kind>-<key>`), as the backend's `PlaceCatalog` expects, so replacing a host's place in the app never strands another host.
- **Members: coarse only.** Each demo member's home area is a `Place` with `isApproximate`, the city centre snapped to the centre of a 0.04 degree cell (`snapToMemberCell`, the same rule as `GeoMath.SnapToMemberCell` in the backend), a label of locality, region and country, and no service radius. No precise member position exists in the scenario.
- **Skills** (`skills.ts`): the scenario's plain skill words resolve to slugs of the taxonomy in `prisma/skills` (a short explicit table, then slug, then alias). Words with no honest match stay free text. Member skills get `UserSkill.skillNodeId`; each opportunity gets `OpportunitySkill` links (one per node).
- **Fill-in for rows seeded earlier.** The first live seed predates places, and `createMany` never updates, so `seed` also fills `workMode`/`placeId` (and `isRemote` on opportunities), `homePlaceId`/`travelRadiusKm`, the `VERIFIED` tier (only from `ANONYMOUS`) and `skillNodeId`, each only where the column is still empty. A member skill the taxonomy migration's backfill parked on a custom (`UNREVIEWED`) node is moved to the curated node its word maps to; opportunity links the backfill already made are left as they are (the unique pair makes the seed's own link a no-op). The second run reports zero in "Filled in on existing rows". Deferred: if someone replaces a pilot host's place in the app, the old `pilot-place-*` row is deleted with it and the next seed would insert it again as an unreferenced row (`remove` still deletes it).
- **Images are not seeded**: the repository carries no durable public image per project, and uploads go through a member session (storage folders `projects`/`posts`), which demo accounts do not have.

## Marking and removal

- Every row's id starts with `pilot-` (`PILOT_ID_PREFIX` in `build.ts`). Removal deletes `id LIKE 'pilot-%'` per table, children first, plus the feed cards the projector derived from pilot rows (`Post.sourceId` or author carrying the prefix) and their likes, comments and alerts. Nothing else is selected; `qa-*` rows and real members are never matched.
- Demo members: id `pilot-user-<name>`, address `<name>@pilot.ardanova.test` (`.test` is reserved, nothing is delivered), no linked account, no password, no verified email address (`emailVerified` stays empty), the `VERIFIED` member tier (never `PRO`, which only an AZOA-attested identity earns), `image` empty so the avatar shows initials, and a bio that ends "Demo account from the PrimusNeo pilot scenario. Not a real person." Project tag `pilot-demo` marks projects.
- Re-running is a no-op: rows are inserted with `skipDuplicates` on their deterministic ids and never updated. The one exception is the fill-in step below, which only writes columns that are still empty and so also finds nothing on a second run.
- Seeding refuses when a real row already owns a slug or address the scenario needs, or when the reference tags are missing (apply migration `20261204120000_tag_metadata_and_industry_categories` first).

## Guard

`seed`, `verify` and `remove` all refuse unless:

1. `DATABASE_URL` is set in the calling shell (the script passes it to Prisma explicitly, so a stray `.env` cannot pick the database), and
2. `PILOT_SEED_CONFIRM` equals `seed-pilot:<host>:<port>/<database>` for that URL. The refusal prints the exact value, so the operator has to have read the target.
3. For a non-loopback database, also `PILOT_SEED_DEPLOYMENT_KEY` and `PILOT_SEED_HEALTH_URL`: the script reads `<health url>/api/health` and requires its `deploymentKey` to equal the expected key (the same marker the `uxqa` adapter checks). Run it with the deployment's own `DATABASE_URL` (for example `railway run --service <client>`), so the key proves the deployment the database belongs to. The guard cannot prove that a URL belongs to that deployment by itself; the confirmation string is what makes the operator state the target.

## Commands

From `ardanova-client`, after `npm ci` and with the migration applied:

```bash
# local throwaway database
export DATABASE_URL="postgresql://postgres:<password>@127.0.0.1:5433/<throwaway>"
export PILOT_SEED_CONFIRM="seed-pilot:127.0.0.1:5433/<throwaway>"
npm run seed:pilot -- --dry-run   # plans, preflights, writes nothing
npm run seed:pilot                # inserts what is missing
npm run seed:pilot:verify         # pilot rows, then all rows in the same tables
npm run seed:pilot:remove         # deletes the pilot rows
```

`PILOT_ANCHOR=<ISO date>` fixes the "now" the timestamps are measured from (default: the current hour), which is how the tests get identical rows.

## Feed

Cards come from the backend's pull projector, never from hand-inserted rows. The timer only reads rows changed in the last ten minutes, and the scenario's rows are older, so after seeding an operator runs the admin backfill (dry run first): `POST /api/admin/feed/backfill?dryRun=true`, then `?dryRun=false`. Against a migrated throwaway database that pass projected 559 cards from the 818 source rows it examined: 166 member-joined, 115 task-completed, 84 project-update, 72 milestone, 44 job-post, 30 project-launched, 23 funding-progress, 12 guild-update, 9 guild-founded, 4 event-scheduled. A second pass projected none. The 37 field notes are member-written posts with hashtags and are not cards of their own.

## Why every money row is inert

The seed writes none of: `PayoutRequest`, `PayoutSaleQuote`, `CashOutIntent`, `FundingIntent`, `EconomicSettlement`, `EconomicOutbox`, `TokenAllocation`, `TokenBalance`, `ProjectInvestment`, `HoldOpenIntent`, `ReleaseMandateAttempt`, `TaskCommerceAgreement`, `TaskEscrow`. The flow test counts all of them after a seed and requires zero. The one economic-looking table it does write is `ProjectTokenConfig`, as display-level funding progress, and no worker selects it:

| Worker                                                      | What it selects                                                        | Pilot rows it can match |
| ----------------------------------------------------------- | ---------------------------------------------------------------------- | ----------------------- |
| `ParkedPayoutReconcilerService`                             | `PayoutRequest` with status `PROCESSING`                               | none written            |
| `EconomicOutboxHostedService` and dispatch                  | `EconomicOutbox` and `EconomicSettlement`                              | none written            |
| `SettlementPendingPromoterService`                          | `FundingIntent` in `SETTLEMENT_PENDING` or stale `DRAFT`               | none written            |
| `ReleaseMandateHostedService` sweep (`ListCandidatesAsync`) | `TokenAllocation` with a `workerHoldId` and status `DISTRIBUTED`       | no allocations written  |
| hold and award logic in `TokenBalanceService`               | `TokenAllocation` and `TokenBalance` rows, on request                  | none written            |
| feed projector                                              | reads `ProjectTokenConfig` for funding marks, writes only `Post` cards | no money effect         |

Each `ProjectTokenConfig` is `PENDING` with no asset, definition, mint, treasury, provisioning or deadline fields, no supply allocated or distributed, a gate of `FUNDING`, `ACTIVE` or `SUCCEEDED` (never `FAILED`), and a `unitsDisclosure` that says the units are sample data that are not issued, sold or redeemable. Project goals use the ledger unit `USD` because the feed reads the goal and the raise in dollars; the numbers are illustrative. Shop items are listings only: the project storefront text says nothing can be bought, and ordering needs member sessions that demo accounts do not have.

## Files

- `people.ts`, `guilds.ts`, `projects/*.ts` (one file per industry), `events.ts`, `proposals.ts`, `products.ts`, `posts.ts`: the data.
- `scenario.ts` joins the data; `build.ts` turns it into rows with deterministic ids (pure); `seed.ts` writes, verifies and removes; `guard.ts` and `run.ts` are the command.
- `geo.ts`, `skills.ts`: places, work modes and taxonomy mapping. `scenario.test.ts` (data and row integrity), `geo.test.ts` (places, modes, coarse members, skills), `guard.test.ts`, and `pilot-seed.flow.test.ts` (real Postgres: migrate, seed twice, read back, remove; runs when `ARDANOVA_TEST_POSTGRES` is set, for example `Host=127.0.0.1;Port=5433;Username=postgres;Password=<password>`).
- Tag reference data and the new categories are described in `src/lib/AGENTS.md` and `prisma/migrations/README.md`.
