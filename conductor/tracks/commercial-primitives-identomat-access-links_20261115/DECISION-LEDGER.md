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
