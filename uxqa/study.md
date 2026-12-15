---
type: UX Study
title: "ArdaNova UX QA + research study"
description: Target, guard, adapter, routes, gold tasks and safety rules for agent-swarm UX passes against the released Railway environment.
timestamp: "2026-10-25"
---

# ArdaNova - UX study

## Product

ArdaNova is a project-funding and work-for-stake platform: creators provision a
project with its own token, sponsors fund it (fiat -> ARDA -> project token),
and freelancers join projects for stake or pay, settled through the AZOA node.
This study focuses on the financial side: cash-out (withdraw / payouts), wallet
balances, add-funds, invest and settlement surfaces, hunting edge cases.

## Target environment

- **Base URL:** https://ardanova-client-production.up.railway.app (the released
  Railway QA deployment; despite the environment's name it is the team's QA
  target, BFF runs ASPNETCORE_ENVIRONMENT=Staging and reports economy=disabled
  until value rails are provisioned)
- **Guard:** `GET /api/health` -> `deploymentKey` must equal
  `qa-ardanova-a876ca12` (set only on this service; a real production
  deployment never carries it). Deny-listed hosts: none yet - add any future
  custom production domain here.
- **Mail:** no mail paths on the financial surfaces; Google OAuth is bypassed
  by the adapter (no real sign-in emails).
- **Who owns it / how it is reset:** Jade Zaher; Railway project
  `a876ca12-bbf8-4c84-bce7-2c4268f3296c`. No automated reset - fixtures are
  marker-tagged (`uxqa`) and personas are namespaced (`qa-*`).

## Session adapter

- Seed: `node uxqa/adapter/adapter.mjs seed {personas} {out}`
- Link: `node uxqa/adapter/adapter.mjs link {handle}`
- Guard: `node uxqa/adapter/adapter.mjs guard`
- AZOA (see `uxqa/adapter/AGENTS.md`): `azoa-register|azoa-attest|azoa-link <handle...>`,
  `seed {personas} {out} --azoa`, `rows <query> <handle>`
- Handle rule: `^qa-[a-z0-9-]+$`
- Sessions file: `uxqa/.secrets/sessions.json` (gitignored; never printed)
- Mechanism: `railway ssh` into the Ardanova-Client service; a pushed-over-stdin
  script upserts `qa-*` users with Prisma and mints Auth.js v5 session JWEs with
  the in-container AUTH_SECRET (secret never leaves the container). STATUS:
  skeleton - finish + smoke once the client deploys (blocked on azoa-sdk publish).

## Routes and API

- Routes dir: `ardanova-client/src/app` (next-app)
- API style: tRPC at `/api/trpc`; REST under `/api/`

## Gold tasks (pass 02 Phase A set, frozen at smoke 2026-12-02; pass-01 set retired: see passes/01 for its predicates)

Strings frozen from the deployed build: apply control is "Send application" (inline form, not an "Apply" button); detail-page URL predicates exclude `/create`; vote gate copy "You can vote here once a project organiser confirms your membership."; FEATURE_ABSENT tasks (near-me, place) are excluded from the rate by the report, not by the harness. Phase B tasks stay in `passes/02-full-app-azoa/gold-tasks.json`.

(retired pass-01 table below, kept for history)

| id | persona | goal (user words) | success |
|---|---|---|---|
| gold-see-balance | qa-gold-sponsor | Find how much money you have available | textVisible ".00" on /portfolio (a rendered amount, not the heading; honest-fail while rails are gated) |
| gold-add-funds | qa-gold-sponsor | Add $5 to your balance with your card | urlMatches checkout.stripe.com |
| gold-withdraw | qa-gold-sponsor | Send $1 from your balance to your own bank | textVisible "On its way" on /portfolio/withdraw |
| gold-sell-units | qa-gold-worker | Sell some of your project units | textVisible "going through" via /swap |

## Safety rules (in addition to the plugin's reference/safety.md)

- Stripe: TEST card 4242 4242 4242 4242 only; amounts <= $25; always UNTICK
  "Save my information with Link" (it demands a phone number otherwise).
- Never touch the `demo-*` personas or the `solar-micro-grid-commons` project
  (the owner's demo state); mutate only `uxqa`-marked fixtures created by
  `qa-*` personas.
- Never change Railway services, variables or deployments; the adapter's
  `railway ssh` seed and its `railway run --service azoa-api` AZOA commands (read-only
  variable use, by NAME) are the only permitted infrastructure touches.
- KYC for real people only through the UI verification flow. Amendment 2026-12-02
  (owner, in chat: "the bypass work allows people to be verified programmatically so
  we can create and test end-to-end QA flows"): test members (`qa-*`) may be attested
  through the AZOA node's operator-attestation door by the adapter, in test posture
  only (node default network devnet/testnet, never mainnet; adapter guard OK; avatar
  email `@qa.ardanova.test`; expiry <= 30 days; fixed reason `uxqa pass-02 test member`).
  No other admin door; no real person; Railway variables are read by name, never changed.
  The operator credential is `NodeOperator__Username` / `NodeOperator__Password` on the
  `azoa-api` service, read from the child process environment only.
- The AZOA node (azoa-api) is shared: probes read public health only, no keys.

## Verification commands (re-run by the coordinator, never trusted from agents)

- Tests: `cd ardanova-client && npx vitest run`
- Typecheck: `cd ardanova-client && npx tsc --noEmit`
- Build: `cd ardanova-client && npm run build`
- Known-red baseline: none

## Machine config

The block below is what the scripts read. Keep it in sync with the prose above;
it wins when they disagree.

```json uxqa-config
{
 "product": "ArdaNova",
 "baseUrl": "https://ardanova-client-production.up.railway.app",
 "guard": { "path": "/api/health", "field": "deploymentKey", "equals": "qa-ardanova-a876ca12", "forbidHosts": [] },
 "session": { "cookieName": "__Secure-authjs.session-token", "cookieDomain": null, "sessionsFile": "uxqa/.secrets/sessions.json" },
 "adapter": { "seed": "node uxqa/adapter/adapter.mjs seed {personas} {out}", "link": "node uxqa/adapter/adapter.mjs link {handle}", "guard": "node uxqa/adapter/adapter.mjs guard" },
 "routes": { "dir": "ardanova-client/src/app", "framework": "next-app", "ignorePrefix": null },
 "api": { "style": "trpc", "prefixes": ["/api/"], "trpcPrefix": "/api/trpc", "proceduresFile": null },
 "playwright": ".omc/qa-harness/node_modules/playwright/index.mjs",
 "browserChannel": null,
 "axePath": null,
 "marker": "uxqa",
 "attemptBudget": 3,
 "lenses": [],
 "goldTasks": [
  {"id":"gold-create-project-photo-place","persona":"qa-organizer-lena","start":"/projects/create","goal":"Put my tool library online with a photo of the hall and its address.","success":{"urlMatches":"^/projects/(?!create$)[a-z0-9-]+$","textVisible":"uxqa-p2 Tool Hall","roleVisible":{"role":"heading","name":"uxqa-p2 Tool Hall"}},"maxSeconds":600},
  {"id":"gold-post-opportunity-with-skills","persona":"qa-organizer-lena","start":"/opportunities/create","goal":"Ask for two volunteers who can build shelves.","success":{"urlMatches":"^/opportunities/(?!create$)[a-z0-9-]+$","textVisible":"uxqa-p2 Hall volunteers","roleVisible":{"role":"heading","name":"uxqa-p2 Hall volunteers"}},"maxSeconds":480},
  {"id":"gold-find-nearby-work","persona":"qa-nearby-joao","start":"/opportunities","goal":"Find a job close to where I am and say I want it.","success":{"urlMatches":"^/opportunities/(?!create$)[a-z0-9-]+$","textVisible":"uxqa-p2 Hall volunteers","roleVisible":{"role":"button","name":"Send application"}},"maxSeconds":420},
  {"id":"gold-denied-location-recovery","persona":"qa-nearby-joao","start":"/opportunities","goal":"Look for work near me even though my phone would not share my place.","success":{"urlMatches":"^/opportunities","textVisible":"uxqa-p2 Hall volunteers","roleVisible":{"role":"button","name":"Send application"}},"maxSeconds":420},
  {"id":"gold-create-event-correct-time","persona":"qa-guild-ivo","start":"/events/create","goal":"Schedule our meetup for next Saturday at 7 in the evening.","success":{"urlMatches":"^/events/[a-z0-9-]+$","textVisible":"uxqa-p2 Hall meetup","roleVisible":{"role":"heading","name":"uxqa-p2 Hall meetup"}},"maxSeconds":420},
  {"id":"gold-create-guild-and-announce","persona":"qa-guild-ivo","start":"/guilds/create","goal":"Start a club for our members and tell them about the meetup.","success":{"urlMatches":"^/guilds/[a-z0-9-]+$","textVisible":"uxqa-p2 Hall guild","roleVisible":{"role":"heading","name":"uxqa-p2 Hall guild"}},"maxSeconds":480},
  {"id":"gold-vote-by-screen-reader","persona":"qa-reader-miriam","start":"/governance","goal":"Cast my vote on the open proposal.","success":{"urlMatches":"^/governance/[a-z0-9-]+$","textVisible":"Your vote","roleVisible":{"role":"status"}},"maxSeconds":420},
  {"id":"gold-keyboard-reach-portfolio","persona":"qa-worker-chidi","start":"/dashboard","goal":"Get to the page that shows my money using only the keyboard.","success":{"urlMatches":"^/portfolio$","textVisible":"Portfolio","roleVisible":{"role":"heading","name":"Portfolio"}},"maxSeconds":240},
  {"id":"gold-see-balance-honest","persona":"qa-backer-tomas","start":"/portfolio","goal":"Find how much money I have available.","success":{"urlMatches":"^/portfolio$","textVisible":"$0.00","roleVisible":{"role":"heading","name":"Portfolio"}},"maxSeconds":180}
 ],
 "targets": { "goldSuccess": 0.8, "newHigh": 0, "frictionTolerance": 0.1, "routeCoverage": null },
 "fixRepo": null,
 "testCommand": "cd ardanova-client && npx vitest run",
 "typecheckCommand": "cd ardanova-client && npx tsc --noEmit",
 "buildCommand": "cd ardanova-client && npm run build",
 "baseRedFile": null,
 "hooks": { "afterFix": "git push origin main", "waitDeploy": "node uxqa/adapter/wait-deploy.mjs", "beforePass": null },
 "extraRules": [
  "Stripe TEST card 4242 only, amounts <= $25, always untick Link save",
  "Never touch demo-* personas or solar-micro-grid-commons; mutate only uxqa-marked fixtures owned by qa-* personas",
  "Never change Railway services, variables or deployments",
  "Real people: KYC only through the UI verification flow. Test members (qa-*) may be attested through the AZOA operator-attestation door by the adapter (owner sanction 2026-12-02), test posture only; no other admin door; variables read by name, never changed",
  "Node probes read public health only, never with keys"
 ]
}
```
