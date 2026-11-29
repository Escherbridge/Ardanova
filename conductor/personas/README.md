---
type: index
title: Reader personas for the ArdaNova content loop
status: hypothesis
---

# Reader personas

Reader profiles for public writing (notes, patterns, news). They are **not** the UX QA test
personas in `uxqa/passes/*/personas.json`, which are seeded accounts by economic segment
(unverified-sponsor, verified-worker, ...). These describe who reads and shares an essay.

Every persona is `status: hypothesis` until a real reader signal (a reply, a survey, analytics,
an interview with consent) is filed and cited. No interviews, members or communities were
invented to write them; "Evidence" lines cite repo files only.

| File | Persona | Core question |
|---|---|---|
| [organiser.md](organiser.md) | The co-op organiser | Can money or a loud clique capture our decisions? |
| [contributor.md](contributor.md) | The contributor who wants credit | Will the work I did be seen, and by whom? |
| [steward.md](steward.md) | The steward / moderator | How do I keep a record people trust without becoming the gatekeeper? |
| [wary-neighbour.md](wary-neighbour.md) | The neighbour who distrusts platforms | Is this another app that watches me? |
| [local-producer.md](local-producer.md) | The small local producer | Will this help me and the people around me, or cost me time? |
| [referrer.md](referrer.md) | The person who brings others in | Can I vouch for this without being embarrassed later? |
| [token-sceptic.md](token-sceptic.md) | The crypto and token sceptic | Is this a token scheme in a co-op costume? |

Metaphor material: [metaphor-bridges.md](metaphor-bridges.md). Rules:
[../content/editorial-rules.md](../content/editorial-rules.md). Calendar:
[../content/editorial-calendar.md](../content/editorial-calendar.md).

## Citation key (used across these files)

Line numbers are on `origin/main` at `ddccb72` (2026-11-28). Re-check before publishing.

| Key | Path |
|---|---|
| GOV | `ardanova-backend-api-mcp/api-server/src/ArdaNova.Application/Services/Implementations/GovernanceServices.cs` |
| FEED | `ardanova-backend-api-mcp/api-server/src/ArdaNova.Application/Feed/AGENTS.md` |
| RANK | `ardanova-backend-api-mcp/api-server/src/ArdaNova.Application/Feed/FeedRanking.cs` |
| CLAIM | `ardanova-backend-api-mcp/api-server/src/ArdaNova.Application/Tasks/TaskClaimRule.cs` |
| CFG | `ardanova-backend-api-mcp/api-server/src/ArdaNova.API/appsettings.json` (lines 26-41) |
| TERMS | `ardanova-client/src/app/terms/page.tsx` (section from line 45; "simulated" at 47; "do not automatically create..." at 49-50; "A record here is not a promise..." at 50-51) |
| MEMBER | `ardanova-backend-api-mcp/api-server/src/ArdaNova.Domain/Models/Entities/ProjectMember.cs` |
| WRITING | `ardanova-client/src/lib/writing.ts` (note and pattern slugs) |
| REVIEW | IDs such as B-H5 refer to the 2026-11-29 content review held outside this repo (`content-review-2026-11-29/azoa-ardanova.md`, Part B) |
| AUTH | `ardanova-client/src/server/auth/config.ts:328-333` (Google is the only provider) |
