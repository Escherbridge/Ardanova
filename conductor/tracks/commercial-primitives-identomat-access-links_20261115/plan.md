---
type: plan
track_id: commercial-primitives-identomat-access-links_20261115
loop_template: plan-execute-review-critique-futurist
---

# Implementation Plan: ArdaNova Consumer Integration

## Scope Partitions
- Partition A (`ardanova-gitlink-backend-prisma`):
  - `contracts/azoa-upstream` gitlink bump to AZOA `main`
  - `ardanova-client/prisma/schema.prisma`, `prisma/migrations/20261115000000_commercial_primitives_and_receipts/migration.sql`
  - `ardanova-backend-api-mcp/api-server/src/ArdaNova.API/Controllers/CommercialDocumentsController.cs`, `DTOs/CommercialPrimitivesDtos.cs`, `ArdaNova.Application/.../{AzoaDeferralLedger,CommercialDocumentsService}`, `ArdaNova.Application.Tests/.../CommercialDocumentsServiceTests.cs`
  - `appsettings*.json` (`Azoa:OnRamp`, `Azoa:ClaimInvites`)
- Partition B (`ardanova-client-ridealong-ui`):
  - `ardanova-client/src/lib/azoa-money/{contracts,access-step,screens,shared-contract-parity.test}.ts(x)`
  - `ardanova-client/src/server/api/routers/money.ts`
  - `ardanova-client/src/lib/api/ardanova/endpoints/azoa-custodial-account.ts`
  - `ardanova-client/src/components/azoa/custodial-account-card.tsx`
  - `ardanova-client/src/components/portfolio/commercial-center.tsx`
  - `ardanova-client/src/app/portfolio/page.tsx`, `src/app/settings/payouts/page.tsx`, `src/app/invest/**` UX copy polish

## Phase Checklist
- [x] Phase 1: Contract mapping & BFF schema verification
- [x] Phase 2: Backend, Prisma schema/migration, tRPC router, and React UI integration
- [x] Phase 3: Adversarial security, backward-compatibility, and GTM UX review (`REVIEW.md`, `CRITIQUE.md`)
- [x] Phase 4: Final post-edit verification (`verify-azoa-sdk-pin.mjs`, `prisma validate`, `vitest`, `eslint`, `dotnet test`) & gitlink-pinned commit on `main`
  - `ardanova-client`: `node scripts/verify-azoa-sdk-pin.mjs` (`^0.6.0` consistent), `npx prisma validate` (valid), `npx vitest run src/lib/azoa-money src/server/api/routers/money.test.ts src/components/azoa src/app/invest` (8 files / 56 tests passed), `npx eslint` (0 errors across all 10 modified/added files), `npx tsc --noEmit` (0 errors outside `src/lib/zod/modelSchema/*.ts`, which targets `zod@4.6.7` vs preserved Windows `node_modules/zod@3.25.76`).
  - `ardanova.sln`: `dotnet test ardanova.sln --no-restore --verbosity minimal` -> `ArdaNova.API.Tests` (603 passed, 48 skipped, 0 failed), `ArdaNova.Application.Tests` (1,539 passed, 72 skipped, 0 failed).
