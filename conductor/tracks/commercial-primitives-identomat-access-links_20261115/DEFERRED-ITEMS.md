---
type: deferred-items
track_id: commercial-primitives-identomat-access-links_20261115
---

# Deferred Items Ledger (ArdaNova)

| ID | Capability / Step | Status | Reason & Unblock Action |
| --- | --- | --- | --- |
| DEF-ARDA-01 | `npx prisma migrate deploy` | Deferred (`P1001`) | Remote PostgreSQL endpoint `switchyard.proxy.rlwy.net:15034` is unreachable from offline local execution. Run `npx prisma migrate deploy` inside deployment/release pipeline with database network access. |
| DEF-ARDA-02 | Live Identomat KYC/KYB verification | Deferred (`PendingVendorCredentials`) | Identomat vendor keys pending (`"identomat will take time"`); calls record structured entries in `AzoaDeferralLedger` and render `PendingVendorCredentials`. Configure Identomat credentials and verify live webhook callbacks. |
| DEF-ARDA-03 | `azoa-sdk` upstream npm release publish | Pending publish | `ardanova-client/node_modules/azoa-sdk` is synchronized locally with `sdk/azoa-wallet`; publish updated tarball to registry before triggering clean remote `npm ci` Docker/CI builds. |
| DEF-ARDA-04 | Real-money cash movement activation | Gated (`PAY-D03`) | Awaits live provider credentials, completed DB migrations, and explicit owner authorization. |
| DEF-ARDA-05 | Full-repo `npx tsc --noEmit` on `src/lib/zod/modelSchema/*.ts` | Local Windows env mismatch | `package.json` and `package-lock.json` specify `zod@4.6.7` (`z.cuid()`), while preserved local Windows `node_modules/zod` is `3.25.76`. Filtered check confirms `0` TypeScript errors outside `src/lib/zod/modelSchema/*.ts`; CI with clean `npm ci` resolves `zod@4.6.7`. |
| DEF-ARDA-06 | Identomat vendor client | Deferred (`IDENTOMAT_CLIENT_NOT_IMPLEMENTED`) | No code calls Identomat; the session endpoint is a status stub and nothing gates on it. Real KYC is the AZOA custodial `beginKyc` path. Revisit when vendor credentials arrive. |
| DEF-ARDA-07 | Access links are stateless | Deferred | Signed links are time-boxed (max 120 min) and subject-bound but not single-use or revocable, and no `/access/*` consumer page exists yet. Add a consumption record before any link authorises a state change. |
| DEF-ARDA-08 | Invoice `pay` is issuer-attested | Deferred | `POST invoices/{id}/pay` lets the issuing member mark their own invoice paid; it feeds only their own statement totals and moves no money. Do not read `Paid` as settled funds. |
| DEF-ARDA-09 | Receipts for sales and receipt form cleanup | Deferred | Receipts cover allocations only; sale-id receipts and removal of the now-ignored free-form fields in `OwnershipReceiptsPanel` remain. |
