---
type: doc
scope: uxqa/adapter
---

# uxqa/adapter - session + AZOA adapter

Terse notes for the pass-02 adapter gaps (spec: `uxqa/passes/02-full-app-azoa/adapter-gaps.md`).

## Files

| File                  | Role                                                                                  |
| --------------------- | ------------------------------------------------------------------------------------- | ------ | ----- |
| `adapter.mjs`         | CLI: `guard`, `seed [--azoa]`, `link` (still refuses, G10), `rows`, `azoa-register    | attest | link` |
| `target.mjs`          | Study target constants + public guard check                                           |
| `guards.mjs`          | Pure refusals: qa-\* handle, qa email, node posture, expiry cap, seed role allow-list |
| `azoa-node.mjs`       | AZOA node HTTP doors; errors carry status/code only                                   |
| `azoa-flow.mjs`       | register (G2), attest (G3), link (G4), seed orchestration (G5) with injected deps     |
| `azoa-runner.mjs`     | Entry run under `railway run --service azoa-api` for operator-credentialed steps      |
| `rows-queries.mjs`    | G6 named Prisma `findMany` selects, run in the Ardanova-Client container              |
| `../checks/chain.mjs` | G7 testnet indexer verifier                                                           |

## Credential handling (why `railway run`, not `railway ssh`)

`railway run --service azoa-api` puts that service's variables in the child's environment; the runner reads only
`NodeOperator__Username` / `NodeOperator__Password` (the node operator login, `Services/Admin` in the azoa repo).
Nothing is put in argv, stdout or on disk. Register needs no credential and runs without railway. Each
operator door is `POST /api/operator/session` -> bearer -> `POST /api/operator/users/{id}/kyc-attestation`.

## Gate and posture

`GET {node}/api/network` is public: `defaultNetwork` must be devnet/testnet (mainnet or unreadable = refuse);
`seed --azoa` additionally needs `blockchainMode=live` on testnet, else it prints `SKIPPED node not Live testnet`.

## Handoff availability on the target API

`money.createHandoff` (link, existing-account and claim modes) is refused unless the target API has `Azoa__ClaimInvites__Enabled=true`
and either `Azoa__ClaimInvites__Delivery=email` or the QA member's id starts with a listed prefix. QA members are `qa-*`, so on the QA
API set `Azoa__ClaimInvites__OperatorStubSubjectPrefixes__0=qa-` (no `Delivery` value needed): they may use the node's `operator_stub`
delivery that this adapter reads, and every other member is still refused, so the dead panel is never shown to a real member.

## Link flow deviation from the spec

The node has no operator door that issues a link code. The real flow is: ArdaNova `money.createHandoff` (member
cookie) -> operator reads the `operator_stub` delivery (`GET /api/operator/member-handoff-deliveries/{id}`) for the
claim token -> member signs in on the node (`/api/user/handoffs/link/sign-in`, password generated at register and
kept in `uxqa/.secrets/azoa.json`) -> `/{id}/link/approve` returns `linkCode` -> ArdaNova `money.confirmAzoaLink`.
UNVERIFIED live: the claim token is present only for custodial-ownership handoffs; a claimed handoff has none and
the adapter refuses rather than improvising. The node routes live on branch `feat/member-link-existing-account`
and attestation on `feat/operator-attested-verification` (neither on node `main` at 2026-12-02).

## Claim mode (`seed --azoa --mode claim`, `azoa-claim`, `azoa-attest-claimed`)

Begin always provisions the member's own child account, and the node refuses to link an existing account over it
(`CUSTODIAL_STATE_PRESENT`). Claim mode drives the product's new-account flow instead: ArdaNova `money.createHandoff`
-> operator reads the `operator_stub` delivery (requestId, targetUserId, claim token) -> `POST /api/user/claim`
(anonymous; sets a generated password for the child) -> `POST /api/user/handoffs/{id}/approve` with that session
-> the claimed child is attested through the same operator door and G3 guards. The claimed account is kept under
`claim` in `uxqa/.secrets/azoa.json`; nothing secret is logged. Handoff begin is limited to 3/hour per member:
one begin per persona per run.
