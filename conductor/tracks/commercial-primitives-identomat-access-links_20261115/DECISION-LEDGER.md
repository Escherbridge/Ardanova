---
type: decision-ledger
track_id: commercial-primitives-identomat-access-links_20261115
updated: 2026-11-15
---

# Decision Ledger: ArdaNova Commercial Integration

| Decision ID | Decision | Rationale | Status |
| --- | --- | --- | --- |
| ARDA-COM-01 | Reference AZOA canonical JSON schema via gitlink `contracts/azoa-upstream/contracts/commercial-primitives.v1.json` and enforce CI/test parity via `shared-contract-parity.test.ts`. | Guarantees zero drift across AZOA, `azoa-sdk`, ArdaNova .NET API, and Next.js BFF. | Accepted & Implemented |
| ARDA-COM-02 | Unlock non-blocking code-level feature gates (`Azoa:OnRamp`, `Azoa:ClaimInvites`) while preserving server-side fail-closed `PendingVendorCredentials` and `AzoaDeferralLedger` entries. | Removes software feature flags locally while honoring missing external Identomat credentials and `PAY-D03`. | Accepted & Implemented |
| ARDA-COM-03 | Keep legacy 5-key `handoffSchema` response intact by making `signedAccessUrl` optional. | Preserves existing BFF test contract while delivering minted access URLs where supported. | Accepted & Implemented |
| ARDA-COM-04 | Ownership receipts are issued only from the caller's own `TokenAllocation`; units, holder class, project, chain proof and verification status are read from that row and request-supplied values are ignored (fiat value stored as 0). An unknown or foreign allocation id returns the same refusal. | A receipt is an ownership attestation; the free-form request let any member mint a receipt for units they do not hold. | Accepted & Implemented (2026-11-27) |
| ARDA-COM-05 | Signed access links fail closed unless the environment is explicitly named Development/Test/Testing; the in-source fallback key is never used for an unnamed environment. Link signatures use a key derived from the configured secret (`ardanova:commercial-link:v1`), never the raw `ACTOR_ASSERTION_HMAC_KEY`. Return URLs must be same-origin or a single-slash path; target ids may not contain `|` or control characters (the signed canonical string is `|`-delimited). | An unset `ASPNETCORE_ENVIRONMENT` is what a real deployment can look like; domain separation keeps the link endpoint from being a signing oracle under the actor-assertion key. | Accepted & Implemented (2026-11-27) |
| ARDA-COM-06 | The Identomat session endpoint never returns a vendor session URL: no Identomat client exists, so even with credentials set it reports `PendingVendorCredentials` with reason `IDENTOMAT_CLIENT_NOT_IMPLEMENTED`. KYC remains AZOA-owned (contract 1.1). | The previous code invented `{IDENTOMAT_BASE_URL}/sessions/{hash}` and reported `Pending` once keys were present. | Accepted & Implemented (2026-11-27) |
