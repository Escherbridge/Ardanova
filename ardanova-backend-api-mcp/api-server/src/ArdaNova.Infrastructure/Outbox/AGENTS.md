# Economic outbox persistence

`EconomicOutboxLeaseStore` uses EF conditional updates as the single-winner
claim, renewal, and lease-finalization primitive. A dispatch claim requires its linked
settlement to remain `PENDING_DISPATCH`; a reconciliation claim requires
`AWAITING_RECONCILIATION`. Renewal and finalization guard the leased outbox,
expected settlement state, and settlement version; finalization does so in one
local transaction. It is
intentionally a persistence seam: it records only pending, submitted, or
reconciliation-required state, never an allocation, payout, or confirmed
settlement. The runtime gateway is disabled by default; a future transport must
preserve the stable idempotency key, canonical base-unit amount, and lease check
before enabling hosted execution. Gateway calls use a linked deadline shorter
than the renewed lease; a local deadline enters reconciliation while caller
cancellation still propagates. The hosted loop is registered only when
`Azoa:EnableSettlementOutboxWorker=true`; each cycle is batch-bounded and uses a
fresh dependency-injection scope. Funding readiness requires both that actual
registration and a selected gateway attesting the complete canonical funding
contract.

# Timed chasers

Two hosted services in this directory exist so an operator's read is a FALLBACK rather than
the only path a stuck row can move.

`SettlementPendingPromoterService` promotes settlement rows that fell pending (OI-88b).
`ParkedPayoutReconcilerService` chases parked unit sales under the ORIGINAL key, which is a
read of a receipt and can only ever observe the first submission (OI-86b) — see
`Application/Services/Implementations/AGENTS.md`, "Cash out", for why a parked row keeps its
units LOCKED.

Both register their options singleton ALWAYS and their hosted service unless their own flag
is explicitly `false`, so a blank or missing setting resolves to "the chaser runs" rather than
to silence. Both are registered from `Infrastructure/DependencyInjection.cs`; without those
two lines the services compile, are tested, and never run — which is the recorded defect
class in RUNBOOK.md §2, a claim in prose that is not a control in code.

# Dispatch ceiling

`EconomicOutboxDispatchService` bounds one settlement's attempts with a single counter
(`_maximumAttempts`, `DefaultMaximumAttempts = 10`, overridable at construction), but the
counter ends in TWO OPPOSITE outcomes depending on which claim kind ran out, because a
refusal and an unreadable result are not the same fact:

- **`DispatchCeiling`** fires only after every DISPATCH attempt was refused in a way the
  gateway itself called safely retryable — its own word that THOSE attempts moved nothing.
  It is the one refusal this seam may make TERMINAL, but only once nothing else can have
  landed: when the settlement carries an unanswered send (`EconomicOutboxLease.SubmittedAt`
  — the request path's lost answer, or a dispatch lease that expired mid-attempt), the
  worker first reads the receipt by key (`DecideClosingAsync`, round 5 H1; same for
  `ReadinessRefundDue`). Accepted -> recorded SUBMITTED; on a node attested to enforce
  `Admit-Before`, NOT_FOUND from a read started past the window -> `FinalizeAsync`'s
  `isDispatchCeiling` drives outbox and settlement to `FAILED` and a Critical alert says what to
  give back (for an EXCHANGE: nothing — it debited nobody), and inside the window -> stays
  PENDING until it is proof; unreadable, or ANY NOT_FOUND while enforcement is not attested -> a
  non-terminal reconciliation ceiling with a "value MAY have moved" alert. A dispatch that ends
  `Unknown` stamps the settlement's `submittedAt` (round 5b MED-1). See
  `Application/Services/Implementations/AGENTS.md` §Node proof.
- **`ReconciliationCeiling`** fires when the node's OUTCOME is still unreadable after
  every RECONCILIATION attempt. It does the opposite on purpose: the settlement stays
  `AWAITING_RECONCILIATION` (an `Unknown` outcome, never `FAILED`), because value MAY
  already have moved and closing the row would hide that fact from whoever looks next.
  An operator must reconcile it against the node by hand before anyone is told it
  succeeded or failed.

This is a different ceiling from the READINESS holding window (`ReadinessRefundDue`),
which ends a settlement that never became dispatchable at all — see
`Application/Services/Implementations/AGENTS.md`, "Reward dispatch hygiene", for why a
readiness refusal must never be spent against this transport ceiling. All three paths —
dispatch, reconciliation, and readiness — alert through the same
`EconomicOperatorAlertCodes` / `OperatorAlertService` seam rather than a bespoke channel
per ceiling, so an operator has one place to watch, not three.

# No-effect reopen

Owner decision F29 (ledger row P3-04, 2026-10-26). AZOA commits before ArdaNova does, and its
exchange receipt store answers by idempotency key, so a receipt **404 carrying the node's own
`NOT_FOUND` envelope** is durable proof that nothing was committed. A reconciliation that reads
one reopens the row for dispatch under the SAME idempotency key, replaying the settlement's
stored terms snapshot unchanged (the request is rebuilt from the row on every claim; nothing is
recomputed, so the node's intent-hash replay check sees the same bytes). A 404 without that
envelope (a proxy page, an unrouted path) is NOT proof: `AzoaExchangeClient.GetReceiptAsync`
maps it to an ambiguous failure, which stays on the reconciliation path like any 5xx or timeout.

`EconomicOutboxDispatchService.NoEffectReceipt` decides, in order:

1. **Quiet window.** A 404 is only acted on once `reconciliationRequiredAt` + the admission
   policy's `ProofWindow` (default 5 minutes, never below the lease until the node enforces
   `Admit-Before`) has passed at the reconcile CLAIM, before its read began. A reopen is a same-key
   resend, never a "nothing was taken", so it needs no attested enforcement. Every dispatch call runs inside a lease renewed just before it and
   carries `Admit-Before` = its claim stamp + W_admit, so past that instant the dispatch that sent
   the request can no longer be admitted. Earlier, the row stays in reconciliation with `AZOA_EXCHANGE_ABSENCE_UNSETTLED` and
   is read again at the window's end. To make this measurable, `FinalizeAsync` now KEEPS the
   first `reconciliationRequiredAt` while a row stays in reconciliation instead of restamping it
   on every poll, which would push the window out forever. The sponsorship request path believes
   a 404 by the SAME window, measured from the release's `submittedAt` and the last claim's
   `lastAttemptAt` (`TryReleaseForDispatchAsync` now stamps the former before the unleased send);
   see `Application/Services/Implementations/AGENTS.md` §Node proof.
2. **Reopen ceiling.** After `MaximumNoEffectReopens` (5) reopens, a further 404 parks the row
   with `AZOA_SETTLEMENT_RECONCILIATION_ATTENTION` and a Critical alert, exactly like the
   reconciliation ceiling: never `FAILED`, re-read hourly, alerted every cycle.
3. **Dispatch ceiling.** If the dispatch attempts already spent reach `_maximumAttempts`, the row
   parks through `ReconciliationCeiling` rather than being dispatched past the ceiling.
4. Otherwise: `Retry` + `AZOA_EXCHANGE_NEVER_LANDED`, which the store turns into outbox
   `PENDING` / settlement `PENDING_DISPATCH`, with the lease's reconciliation stamp cleared.

**Attempt accounting.** `attemptCount` is incremented by every claim. A reopen or a quiet-window
deferral is bookkeeping, not a dispatch, so `FinalizeAsync` refunds that reconciliation claim's
increment (`IsNoEffectBookkeeping`). Ordinary reconciliation polls (5xx, timeout, awaiting node)
still count, as before. Net effect: a settlement that keeps 404ing spends one attempt per real
dispatch, and the reopen ceiling (5) binds before the attempt ceiling (10).

**Reopen count storage.** There is no column for it yet. `EconomicOutboxReopenLedger` carries
it as a `[noEffectReopens=N]` trailer on the OUTBOX row's `failureDetail` (operator-only text;
the settlement's consumer-facing detail is never stamped). The claim reads it into
`EconomicOutboxLease.NoEffectReopenCount` and every finalization re-stamps it, so it survives
each dispatch/reconcile cycle and remains on the row after settlement as an audit note. A
dedicated `noEffectReopenCount` column (DBML first) is owed; when it lands, delete the ledger.

## Value-key guard

Why: AZOA scopes exchange idempotency and receipts to the admitting API key, so a rotated key can re-admit a
settlement the old key already sent and reads NOT_FOUND for it (ledger P6-03). The source of truth is the row, never a
configured pin: an operator-editable pin was the earlier design's flaw (editing it silenced the guard).

- **Stamp, intent-first.** `valueKeyFingerprint` (12 hex of SHA-256 over the key) is written on the settlement and
  its outbox row in the statement that lets a send begin: `TryReleaseForDispatchAsync` (request path) or the FIRST
  dispatch claim in `TryClaimAsync` (worker). `sendStartedAt` is written in the same statement/transaction, before the
  outbound call, and only for a row the running key owns. A stamp is never rewritten.
- **Enforce at use.** `AzoaSettlementGateway.DispatchAsync` and `ReconcileAsync` call `ISettlementValueKeyGuard` before any
  HTTP; a Mismatch (stamp differs, or no running key) or Unproven (no stamp) answers `Retry` with
  `AZOA_VALUE_KEY_MISMATCH` / `AZOA_VALUE_KEY_UNPROVEN`. The gateway is the one door for the worker, the request path and
  the void path, so no caller can read a foreign-key NOT_FOUND as absence. `EconomicOutboxDispatchService.ValueKeyBlocked`
  holds the row where it was (PENDING_DISPATCH or AWAITING_RECONCILIATION), re-checks hourly, raises a Critical
  `AZOA_VALUE_KEY_BLOCKED` alert each cycle, and `FinalizeAsync` refunds the attempt so no ceiling can fire on a block.
  Restoring the stamped key resumes the row by itself.
- **Legacy rows (no stamp).** A row with no stamp that was ever attempted (`submittedAt`, `sendStartedAt` or
  `lastAttemptAt` set) is in flight under a key nobody recorded: it is blocked as Unproven and the claim does NOT stamp
  it, so neither a rotation nor a restart can adopt it. A row nothing ever tried takes the running key at its first
  claim. An operator who can prove which key sent a legacy row stamps it by hand (RUNBOOK). Production held no
  settlement rows when this shipped, so nothing is blocked on deploy.
- **Sale-back is guarded too.** `PayoutValueKeyGuard` (`IPayoutValueKeyGuard`) applies the same rule to `PayoutRequest.valueKeyFingerprint` /
  `sendStartedAt` (columns from migration `20261202000000_money_records_rearm_terms_stamp`); enforcement points and held-row behaviour are in
  `Application/Services/Implementations/AGENTS.md` §Sale-back value key. A payout has no outbox row, so the stamp lives on the payout alone;
  "never attempted" comes from durable fields (no stamp, no `sendStartedAt`, no `processedAt`, no receipt hashes, status PENDING). Legacy: an
  attempted unstamped payout is Unproven under any key (production held no payout rows when this shipped); an unattempted one takes the running
  key at its first send.
  Limits: a PENDING payout sent by pre-stamp code that left no stored trace reads as never attempted, so the RUNBOOK drain precondition covers
  it; never deploy a code change and rotate the key in one window (an old-code instance sends without a stamp). The parked-sale worker batch
  query takes only rows stamped with the running key, so blocked rows cannot starve servable ones; they stay held and counted, and rejoin the
  batch when their key is restored. The `/ready` count loads open payout rows (fine at current volume).
- **Still unguarded.** NOT_FOUND handling on hold, fiat and cash-out reads, and fungible creation keys.
- **Outbox stamp follows the settlement's.** The claim copies the settlement's stamp onto the outbox row in SQL and never writes
  the running key there, so a claim that lost a stamping race cannot leave the two rows disagreeing. The guard evaluates every
  outbox stamp on the settlement (the unique `settlementId` index means one today).
- **Count.** `CountBlockedAsync` evaluates every open settlement row (PENDING_DISPATCH, SUBMITTED, AWAITING_RECONCILIATION) and every open sale-back payout (PENDING, PROCESSING) through the
  same `ValueKeyRule.Evaluate` the gateway uses, so the count and the refusal cannot disagree. It is logged Critical at boot
  and shown as `checks.valueKey` on `/ready` (informational: it never fails readiness, or a restart to restore the old key
  could not deploy). The open-row scan is unindexed on status; fine at current volumes. New work under a new key proceeds: its rows are stamped with the new key and use distinct idempotency keys.
