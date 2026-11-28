---
type: futurist
track_id: commercial-primitives-identomat-access-links_20261115
---

# Futurist Roadmap: ArdaNova Commercial Primitives

1. **Automated Ownership Receipt Issuance on Equity Allocation & Swap**:
   - Emit `OwnershipReceiptDocument` rows automatically inside allocation settlement and sellback completion handlers so every member ledger event produces a verifiable receipt without manual issuance.
2. **One-Click Payment Request Settlement & Reminder Links**:
   - Add `payPaymentRequest` on `CommercialDocumentsController` + `moneyRouter` alongside email/notification dispatch for open capital calls and invoices.
3. **Production PostgreSQL Preflight & Identomat Live Webhook Verification**:
   - Apply `20261115000000_commercial_primitives_and_receipts`, validate live `AzoaDeferralLedger` resolution once Identomat API/Company keys are configured, and unlock cohorts via `DECISION-LEDGER.md`.
