---
type: review
track_id: commercial-primitives-identomat-access-links_20261115
reviewer: adversarial-loop
---

# Adversarial Review: ArdaNova Consumer Integration

## Checked Boundaries
1. **BFF Subject Binding (`expectedSubject`)**:
   - All 14 new commercial procedures in `src/server/api/routers/money.ts` use `subjectProcedure` and `.strict()` Zod input schemas so forged fields (`payerSubject`, `holderSubject`, `userId`) are rejected prior to reaching `.NET`, and every outbound HTTP call carries the signed actor identity.
2. **Handoff Schema Backward Compatibility**:
   - `handoffSchema` keeps `signedAccessUrl` optional so legacy 5-key (`requestId`, `ownership`, `status`, `expiresAt`, `delivery: "operator_stub"`) assertions in `money.test.ts` remain unbroken.
3. **GTM / UX Check**:
   - `WithdrawScreen` (`screens.tsx`) renders a non-blocking `role="status"` notice on `!salesOnly && holdings.error` instead of blocking cash withdrawals with an error alert.
   - `CommercialCenter` (`src/components/portfolio/commercial-center.tsx`) passes `slots={ardaMoneySlots}` and guards rendering when `session?.user?.id` is absent.
   - `invest/success/page.tsx` avoids state mutation inside `refetchInterval` and portfolio/settings copy uses concise action labels per `UI-UX-guidance.md`.
4. **Identomat Credential Deferral & `PendingVendorCredentials`**:
   - `AzoaKycStatus`, `CustodialAccountCard`, `AccountAccessStep`, and `IdentomatVerificationRide` surface `PendingVendorCredentials` accurately without implying identity approval.

## Verification Record
- `ardanova-client`: `node scripts/verify-azoa-sdk-pin.mjs` (`^0.6.0`), `npx prisma validate` (valid), `npx vitest run src/lib/azoa-money src/server/api/routers/money.test.ts src/components/azoa src/app/invest` (8 test files, 56 tests passed), `npx eslint` (0 errors across all 10 touched files).
- `npx tsc --noEmit`: 0 errors across application/test source files (`NON_ZOD_MODELSCHEMA_TS_ERRORS=0`); generated `src/lib/zod/modelSchema/*.ts` expects `zod@4.6.7` (`z.cuid()`) from `package.json`/`package-lock.json` whereas preserved local Windows `node_modules/zod` is `3.25.76` (`DEF-ARDA-05`).
- `ardanova.sln`: `dotnet test ardanova.sln --no-restore --verbosity minimal` -> `ArdaNova.API.Tests` (`603` passed, `48` skipped, `0` failed), `ArdaNova.Application.Tests` (`1,539` passed, `72` skipped, `0` failed).
