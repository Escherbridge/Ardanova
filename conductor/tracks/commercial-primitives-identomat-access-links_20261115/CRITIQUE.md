---
type: critique
track_id: commercial-primitives-identomat-access-links_20261115
---

# Critical Assessment: ArdaNova Gaps & Risks

1. **Remote Database Migration Pending Execution**:
   - `npx prisma migrate deploy` fails with `P1001` (`switchyard.proxy.rlwy.net:15034` unreachable in offline local shell). The SQL migration `20261115000000_commercial_primitives_and_receipts/migration.sql` is validated syntactically with `prisma validate` and EF models compile, but actual PostgreSQL DDL application must run against the live database during release deployment.
2. **Local Vendored `azoa-sdk` Package vs Published Registry**:
   - `node_modules/azoa-sdk` was refreshed locally from AZOA's built `sdk/azoa-wallet` workspace at version `0.6.0` (`verify-azoa-sdk-pin.mjs` passes). Remote CI / Docker builds will require `azoa-sdk` to be published to npm (or packed) before building `ardanova-client` remotely.
3. **`payPaymentRequest` BFF Action**:
   - `InvoiceAndPaymentRequestPanel` supports `onPayPaymentRequest` optionally; ArdaNova currently routes payment requests through hosted `paymentLinkUrl` links and supports direct pay/void mutations on invoices (`payInvoice`, `voidInvoice`). Direct one-click BFF settlement on payment requests is queued for the next cycle.
