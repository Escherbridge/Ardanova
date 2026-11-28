---
type: spec
track_id: commercial-primitives-identomat-access-links_20261115
title: "ArdaNova Consumer Integration: Identomat Access Links, Ride-Along SDK Components & Commercial Primitives"
status: completed
---

# Track Specification: ArdaNova Consumer Integration

## Goal
Integrate AZOA's shared commercial primitives (`contracts/azoa-upstream/contracts/commercial-primitives.v1.json`) into ArdaNova across Prisma, .NET (`ArdaNova.API` / `ArdaNova.Application`), the Next.js tRPC BFF (`src/server/api/routers/money.ts`), and `azoa-sdk/react` UI components:
1. **Shared Contract via Gitlink**: Bind `contracts/azoa-upstream` to AZOA `main` and enforce Zod enum/schema parity via `src/lib/azoa-money/shared-contract-parity.test.ts`.
2. **Database & Domain Entities**: Add Prisma tables and SQL migration (`prisma/migrations/20261115000000_commercial_primitives_and_receipts/migration.sql`) along with regenerated Zod & EF Core entities.
3. **Commercial Documents API (`/api/commercial-documents/*`)**: Expose signed access link minting, Identomat KYC session status/start with `AzoaDeferralLedger`, invoices (create/list/pay/void), payment requests, ownership receipts, and account documents/reports.
4. **ArdaNova Ride-Along UI & UX**: Wire `IdentomatVerificationRide`, `AccessLinkRideAlongCard`, `InvoiceAndPaymentRequestPanel`, `OwnershipReceiptsPanel`, and `AccountDocumentsAndReportsPanel` into `/settings/verification`, `/portfolio/withdraw`, `/portfolio#commercial-center`, and `/settings/payouts`, with clear, non-decision-paper copy and `PendingVendorCredentials` handling.
5. **Gate Unlocking**: Enable `Azoa:OnRamp` and `Azoa:ClaimInvites` while keeping external Identomat keys and real-money activation cleanly deferred/gated.

## Non-Goals
- Mutating unrelated sibling `overseasgenai*` repositories.
- Fabricating Identomat KYC approvals or bypassing live database migration against offline remote hosts.
