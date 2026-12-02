# Azoa transport boundaries

ArdaNova uses several typed HTTP clients so credentials cannot drift across trust
boundaries. There is deliberately no credential-free client: the anonymous
`AzoaPublicNodeClient` was deleted with the self-sovereign avatar path, because
its only caller registered the user's real email on a shared node ArdaNova does
not own.

- `AzoaCustodialNodeClient` sends `Azoa:CustodyApiKey` and accepts only
  `/api/tenant/custodial-accounts` routes. Its key is limited to
  `tenant:provision`, `wallet:manage`, `kyc:read`, and `kyc:submit`.
- `AzoaNodeClient` sends `Azoa:ValueApiKey` only to allocation, fungible-mint, the
  fungible-creation lifecycle steps (`/api/fungible-creation/{operationId}/quote|accept-quote|continue|refresh`)
  and reserve-partition routes. Those calls currently need `nft:mint` and
  `token:create:sign`; the key carries no onboarding or quest authority. Its route
  allowance lives in `AzoaNodeRoutePolicy` in the same file, a SECOND policy type beside
  `AzoaNodePathPolicy` in `AzoaCustodialNodeClient.cs`. The two exist only because a wave
  could not reopen the file holding the first; consolidating them is owed.
- `AzoaProjectTokenNodeGateway` needs BOTH keys: custody to provision, value to sign a
  project token into existence.
- `AzoaCredentialIssuanceClient` sends `Azoa:IssuanceApiKey`, a FOURTH credential whose
  owner must carry the `dapp:manager` role and the `nft:mint` scope. When it does not
  resolve, no issuance node is registered at all and a member card reads "Verification
  pending" rather than claiming a proof ArdaNova does not hold. AZOA has no replay ledger
  on the credential-issue route yet — only the allocation door has one — so the adapter
  sends a stable `Idempotency-Key` and says in its own remarks that the guarantee becomes
  real when the node covers the route, rather than claiming an idempotency it lacks.
- `AzoaCashOutClient` uses the custody key; the node reads the tenant off the key owner.
- `AzoaQuestNodeClient` sends `Azoa:QuestApiKey` only to `/api/quest` routes.
  Authoring requires `dapp:develop` and an API-key owner with the persisted dApp
  Developer role. Current read/validate/signal routes require authentication but
  do not enforce an additional quest scope.

`Azoa:TenantApiKey` is a migration fallback only outside Production. Production
ignores it, requires explicit keys for enabled capabilities, and rejects the
same secret across custody, value, quest and issuance clients. `AzoaCredentialSelection.AreCredentialsSeparated`
compares all four keys (the issuance key is an optional trailing argument, so the three-key `/ready` call in
`Program.cs` still compiles) and `DependencyInjection.cs` refuses to boot in Production on any equal pair. Redirect following stays disabled
for every client so a scoped key cannot cross origins.

Production credentials also pass the shared generated-secret policy: at least
32 UTF-8 bytes, no placeholder markers, and no published README examples. Scope
names describe authority; they are never usable secret values.

All credential-bearing clients reject absolute destinations, query/fragment
suffixes, dot segments, and encoded path delimiters before network I/O. This
prevents URI normalization from moving a scoped key into another route family.

Node response messages are provider-controlled and never cross into API
results verbatim. They can contain stack traces, database details, or secret
material even when wrapped in a nominal error envelope. The transport maps
status codes to stable public messages and logs only request metadata. The
`KYC_FORBIDDEN` signal remains part of the public contract, but its provider
detail is replaced with a fixed message.

## Failure codes

The node's prose is collapsed; its machine `code` is not. `AzoaNodeClient.MapError` copies the
envelope's `code` onto the result (`Result<T>.Code`, see `ArdaNova.Application/Common/AGENTS.md`
§Failure codes), so `KYB_REQUIRED` and the same-key outcomes (`INTENT_FINISHED`,
`INTENT_EXPIRED`, `REQUEST_KEY_IN_USE`, `INTENT_NEEDS_REVIEW`, `REQUEST_VOIDED`, `RAIL_REFUSED`)
reach `MoneyRefusal` as facts rather than call-site guesses. One prose signal is kept on purpose:
the node checkout's KYC refusal shares the consent refusal's `FORBIDDEN` code, so a 403 whose
sentence says the account "has to finish identity verification" collapses to the public
`KYC_FORBIDDEN:` message (`CheckoutKycMarker`) and reads as `setup_required`, not `consent_revoked`. Two labels are the transport's own: a 429 is always
`ARDANOVA_UPSTREAM_RATE_LIMITED` (the only failure anyone may call "busy"), and a route guard
refusing to send is `ARDANOVA_ROUTE_NOT_ALLOWED` - a configuration fault, never a person's KYB.
An empty, unparseable or payload-less 2xx, a timeout and a dropped connection carry NO code: the
request may have been admitted, so they surface as `unconfirmed`, never as busy or final.
A null code field with a message that starts `CODE: ` (live: `TENANT_NOT_FOUND: No child user for that external user id.`) is lifted into the code (`LiftedMessageCode`); `KYC_FORBIDDEN:` is excluded because `CollapseError` already reads it as a sentence. A custodial status 404 coded `NOT_FOUND` or `TENANT_NOT_FOUND` is the setup-needed state (`AzoaCustodialAccountController.Status`).
`NamedCode` also names a bare `FORBIDDEN` 403 from its sentence (account holder -> `ACCOUNT_HOLDER_REQUIRED`,
consent -> `CONSENT_REQUIRED`); a specific code from the node always wins. `AzoaCashOutClient.RefusedWithdrawal`
words the withdraw POST: "nothing was sent" only for a final refusal, otherwise "could not confirm whether
this withdrawal was sent" (see `Controllers/AGENTS.md` §Money refusal codes).

Production accepts AZOA as intentionally disabled only when no capability or
scoped credential is configured. Any partial capability configuration requires
an HTTPS base origin. Base URLs are origins, not arbitrary URIs: credentials,
paths, queries, and fragments are rejected so every typed client has one clear
authority and route policy.

Tenant custody remains anchored to the configured tenant GUID. Every returned
account status must match that tenant and the actor-derived ArdaNova user before
thin avatar, wallet, or KYC references are persisted.

# Fungible-mint consent lifecycle

`POST /api/nft/fungible-mint` no longer answers with a finished asset. The node
(`NftController.FungibleMint` → `FungibleTokenManager.CreateCoreAsync`) admits a durable
creation and returns `FungibleTokenResult.operation` (a `FungibleCreationView`), usually
`202 AwaitingConsent`. `AzoaBackedAlgorandService.DriveCreationAsync` walks it to a
terminal view on `FungibleCreationController` (`api/fungible-creation`):

| View state                                                                          | Step the adapter posts            | Body                                  |
| ----------------------------------------------------------------------------------- | --------------------------------- | ------------------------------------- |
| `AwaitingConsent`, no `quote`                                                       | `{id}/quote`                      | none                                  |
| `AwaitingConsent`, `quote` set                                                      | `{id}/accept-quote`               | `{ version, quoteId }` from that view |
| `Admitted` / `Preparing` / `Prepared`                                               | `{id}/continue`                   | `{ requestId, version }`              |
| anything else non-terminal (`Submitted`, `NeedsOperator`, `ProjectionPending`, ...) | `{id}/refresh` after a poll delay | none                                  |

Terminal: `Completed` (asset id read from THAT view, never the mint's top-level field),
`Cancelled` / `FailedNoEffect` (failure, nothing created). The node answers 200 only for
those three and 202 otherwise; both are success envelopes to the transport.

- **Minted chain.** The terminal view's `chainType` is surfaced as `FungibleAsaCreateResult.ChainType`.
  A `Blockchain:Mode=Simulated` node redirects an `Algorand` request and reports `Simulated`;
  `ProjectTokenService` persists that to `config.assetChain` and resolves the treasury and declares
  partitions on it (falling back to `Azoa:ChainType` only when no chain is reported). A config row
  minted BEFORE this change has `assetChain = Algorand` frozen and will keep asking there.
- **Idempotency-Key.** The node refuses a blank key with 400. `ProjectTokenService` sends
  `project-token-genesis:{config.id}` — one key per config row, so every retry of a
  declaration replays the same operation (and resumes it mid-lifecycle, since the loop
  starts from whatever state the replayed view reports). Only the mint carries the key;
  the step routes are addressed by operation id and version instead.
- **Re-declaration caveat.** `ProvisionAsync` lets an owner re-declare while `assetId` is
  still empty, but the node binds a key to its first intent ("Creation request key belongs
  to a different intent"). That refusal is deliberate here: a re-declaration after a
  half-finished creation must not start a second asset. Freeing a stuck key (node cancel,
  then a new key) is owed, not built.
- **Continuation request id** is a SHA-256-derived Guid of `(operationId, version)`, so a
  retried continue at the same version is the same authorization on the node's audit row.
- **Budget.** `AzoaFungibleCreationBudget.Default` = 30 s total, 1 s poll. A step that does
  not move the state also waits the poll delay, so a stalled step polls instead of spinning.
  On exhaustion the failure names the last state and says a retry resumes; the caller
  (`RecordSetupFailureAsync`) records it. No retries beyond the budget.
- **Route policy.** `AzoaNodeRoutePolicy.IsFungibleCreationStepPath` admits exactly those
  four steps for one addressable operation-id segment (letters, digits, `-`, `_`). The
  path is built by `FungibleCreationStepPath`, which refuses — never escapes — an id that
  fails that rule. `replace`, `cancel` and `attachment` are not on the value key.

# Hold commands

`AzoaHoldClient` (value key) speaks the node's keyed hold door, `HoldCommandsController`
(`api/hold-commands`). There is no `/api/holds` route on the node; the old paths 404'd. Every
award hold is reserve-funded, so each command is a LOCAL node transition that answers 200
`Completed` synchronously, with no wallet and no quote.

| Port call              | Node calls                                                 | Intent                                         |
| ---------------------- | ---------------------------------------------------------- | ---------------------------------------------- |
| `OpenAsync`            | `GET reserve-assets`, then `POST /api/hold-commands`       | `Open`, `definition.fundingSource = "Reserve"` |
| `ReleaseIntoHoldAsync` | `GET reserve-assets`, `GET liabilities/{recordId}`, `POST` | `ReleaseIntoHold` + `next*`                    |
| `RefundAsync`          | same reads, `POST`                                         | `Refund` + `reason`                            |
| `GetAsync`             | `GET reserve-assets`, `GET liabilities/{recordId}`         | —                                              |

- **Body.** `{ intent: HoldCommandIntent, senderWalletId: null, recipientWalletId: null }`. The
  intent's `actorUserId`/`ownerUserId` are `Azoa:TenantId` (the tenant user the value key belongs
  to); `tenantId`/`custodyTenantId` are null because a plain tenant key carries no acting-tenant
  claim, and the node refuses an intent whose tenant differs from the captured credential's.
  `asset` (`HoldAssetIdentity`: chain, network, protocol identity, asset id, holding address) is
  echoed verbatim from the node's own `reserve-assets` / liability read. ArdaNova never builds one.
- **Request keys** are deterministic (`open:{holdId}`, `refund:{holdId}`,
  `release-into-hold:{holdId}:{nextHoldId}`), so a redelivery replays the original receipt. A
  replay with a different intent (for example a recomputed window date) is refused by the node.
- **Response.** `HoldCommandView` reports COMMAND state. A `Completed` command maps to the hold
  state it implies (`Open`→`Held`, `Refund`→`Refunded`, `ReleaseIntoHold`→`ReleasedIntoHold`).
  `Cancelled`/`FailedNoEffect` map to a decline. Anything else maps to `Pending`.
- **Addressing.** The node addresses a hold by `holdRecordId` = SHA-256 over canonical JSON of
  `{Domain:"hold-custody-v1", ChainType, Network(ordinal), ProtocolIdentity, CustodyTenantId,
OwnerUserId, HoldId}` (node `HoldCommandIdentity.Hold`). `AzoaHoldRecordIdentity` mirrors it, and
  both repos pin the same literal vectors (`AzoaHoldClientContractTests` here,
  `HoldCommandIdentityContractTests` on the node). Each network the tenant's reserve exposes on
  the rail is one candidate. A 404 moves to the next candidate, and any other failure stops.
- **Auto-release.** The direct door refuses `autoRelease`/`nextAutoRelease = true` (an automatic
  release needs a release mandate, `api/hold-release-mandates`, which ArdaNova does not call). The
  client refuses it before the wire, and the worker window is enforced by ArdaNova's
  `UnitWindow`. Releasing a window to the worker's wallet is owed, not built.
- **Route policy.** Exactly `POST /api/hold-commands`, `GET /api/hold-commands/reserve-assets` and
  `GET /api/hold-commands/liabilities/{64 lowercase hex}`. The key needs `transfer:sign`.

# On-ramp

`AzoaFiatRailGateway` is the ONE adapter ArdaNova uses to add funds: it calls the node's
`Fiat.USD` rail and nothing else, using the custody key under the same route-family
restriction as every other typed client in this directory (`CheckoutPrefix`,
`PriceSchedulePath`). ArdaNova never holds a card credential, never terminates a payment
webhook, and never names a payment provider anywhere a person can read.

`ArdaOnRampOptions` (section `Azoa:OnRamp`, defined in `AzoaFiatRailGateway.cs`) is this
deployment's own on-ramp configuration, separate from `AzoaSettings`: `Enabled` is the
master switch — off leaves the seam bound to its fail-closed refusal; `AssetId` names the
ARDA asset the money buys, blank meaning nothing is registered; `UnitsPerUsdMinorUnit`
(default `"100"`) is the ONE-TIME genesis price registration — 1 ARDA = $0.01 — not a
per-tick rate, because the live rate is backing-derived from that seed (users think in
dollars; ARDA is at most a derived caption, never the unit a sponsor is asked to reason
in); `MinimumAmountMinorUnits`/`MaximumAmountMinorUnits` bound one payment ($1–$10,000 by
default).

`VoidRequestAsync` is the request-key void (oasis-sleek f2cb4fe8): `POST
/api/fiat/checkout/{account}/requests/{key}/void`, no body, the key ONE escaped segment of the
node's own alphabet (`IsCheckoutVoidPath` refuses anything else, and a dot-only key never leaves).
It returns `voided` or `revealed` (with the same projection a read returns); an outcome word it does
not know, or a reveal it cannot describe, is a `Conflict` - never read as "voided".

`ArdaOnRampPriceScheduleRegistrar` declares that price to the node exactly once, after
boot. It never blocks startup and never throws: an unregistered price makes the on-ramp
issue nothing, which is the fail-closed outcome, so a loud log is the right escalation —
the same shape every other AZOA seam here takes: a refusal to serve, never a refusal to
boot.

# Settlement gateway

`AzoaSettlementGateway` settles ArdaNova's own immutable economic decisions as AZOA
exchange operations — one node call per settlement, carrying token base units only. It
never learns a fiat amount: a settlement whose asset code IS a currency (`FiatAssetCodes`:
USD, EUR, GBP, …) is refused here before the call is made, never sent to the node as if it
were a token unit. Everything the exchange needs beyond the settlement row — the project,
its asset, the reserve partition, both legs, and the declared rate — travels in the
settlement's own immutable terms snapshot, locked at authorization time; unreadable terms
are a refusal here, never a guess.

Reconciliation reads `GET /api/exchange/receipt/{idempotencyKey}`, not an operation id —
the allocation receipt route cannot resolve one, so the durable idempotency key is the
only handle that survives an ambiguous dispatch. Amount accounting is a control, not a
log line: gross is what the payer side gave up, net is what the beneficiary side
received, and the difference is the fee the node kept. A receipt that lands MORE than
ArdaNova authorised is not a bonus — it is unreconciled, and dispatch stops rather than
accepting it.

Only the node's own not-found envelope (`{"isError":true,"code":"NOT_FOUND"}`, HTTP 404) maps a
receipt read to `NotFound`. Any other 404 - a proxy page, an unrouted path on an older node - is
an ambiguous failure (`AzoaNodeClient.SendAsync(..., notFoundNeedsNodeCode: true)`), because the
settlement outbox redispatches on `NotFound` and the payout path unlocks a seller's units on it.
See `Outbox/AGENTS.md`, "No-effect reopen".

**Admission deadline (round 5 H2).** A dispatch whose `AzoaSettlementRequest.AdmitBefore` is set
sends it as the `Admit-Before` header (`AzoaExchangeClient`; strict UTC, whole seconds; never in the
hashed body), and is not sent at all once that instant has passed on this host's clock. The node's 409
`ADMISSION_DEADLINE_PASSED` maps by its CODE to a Retry (`AZOA_ADMISSION_DEADLINE_PASSED`, "this attempt
admitted nothing"); every other 409 on the route stays ambiguous. That is why `AzoaExchangeClient.MapFailure`
now keeps the node's code (it used to drop it). The windows come from `Azoa:Exchange:*`
(`AzoaExchangeAdmissionSettings`), validated at boot (W > W_admit + skew); the same registration
(`AddAzoaExchangeProof`) registers the running key's fingerprint, the per-row guard and the P6-03 boot check. Rationale and the clock assumption:
`Application/Services/Implementations/AGENTS.md` §Node proof.

`DisabledAzoaSettlementGateway` is what is registered when no node is selected to settle:
every capability answer (`CanDispatch`, `CanReconcile`, `HasCurrentOperatorAttestation`,
`SupportsCanonicalFundingSettlement`) is `false`, and it still implements
`ISelectedNodeSettlementCapability` on purpose — readiness is a type test
(`gateway is ISelectedNodeSettlementCapability`), so a disabled gateway that merely
omitted the interface would pass that gate by accident of typing rather than by declaring
what it cannot do.

## Claimed status and handoff

Read ownership before validating the full custody shape. Minimal claimed responses lack
binding, wallet and KYC evidence; associate them only with the request binding and preserve
local mirrors. Never infer claimed consent. Withdrawal chooses the claimed explicit-grant
route or custodial provisioning-consent route from authoritative ownership.

Handoff carries verified server email and an application-controlled return address. Responses
expose metadata and operator-stub state, never tokens or claim URLs. Checkout capabilities
project availability and safe copy; missing configuration key names remain operator-only.

## Payout-account status (AN-1)

`AzoaCashOutClient.DestinationAsync` reads `/account` in two shapes. A member reading their own gets the
full status; a partner (ArdaNova) gets only `available`, `accountOpened`, `readyToReceive`, `statusMessage`
(AZOA marketplace-commerce rev 5, F-R5-1). We read only those four, so both parse. The fields only the full
shape had (`detailsSubmitted`, `outstandingRequirementCount`, `setupUrl`, `setupUrlExpiresAt`) are gone from
`CashOutDestination`, the controller JSON and the client schemas; nothing is derived for them. The SDK's
`PayoutAccountStatus` type still requires them, so `ardanova-client/src/lib/azoa-money/transport.ts` fills
neutral values (`outstandingRequirementCount: 0` hides the SDK's "items still needed" line; `setupUrl: null`).
Tolerance: an absent `available` is true when either readiness flag is present; an absent `statusMessage` falls
back to ArdaNova's own sentence ("Finish payout setup in AZOA. ArdaNova cannot do it for you."). `available:
false` is the rail being off and is worded as such, never as "finish setup". Partner setup POST stays a local
403 `account_holder_required`; ArdaNova cannot set up a payout account for a member.

## Money switches

Four independent server off-switches plus the account-handoff flag, read once at boot into the `MoneySwitches`
singleton (anything but a literal `true` is off): `Azoa:EnableFundingCheckout` (sponsorship), `Azoa:EnableSaleBack`,
`Azoa:OnRamp:Enabled`, `Azoa:EnableCashOut`, and `Azoa:ClaimInvites:Enabled` (the account handoff; it moves no value
but its base default is off too, per the slice entry). All default off in base `appsettings.json`; a deployment turns
each on explicitly. The controllers take `MoneySwitches` as a required constructor parameter, so a host that never
registered it cannot start them (a composition test resolves them from the real container).

Switched off means the controller answers 403 `payments_not_configured` before the service is reached: no row is
written and no AZOA call is made by that route. The client already renders that code as "not available". Only routes
that start new money movement are gated; reads and voids of work already in flight stay open so a member can
resolve saved keys. `GET /api/add-funds/capabilities` reports `switches` (sponsorship, saleBack, onRamp, cashOut,
accountHandoff) and `enforceFundingAuthorization`; `sponsorship` is true only when the switch is on AND (enforcement is
off OR the platform ARDA payment asset exists, read through `IFundingAuthorizationFacts`, cached 15 s), so it
never advertises a checkout the policy would refuse.

**Limit of the switches.** They stop NEW money, not movement in flight. The settlement outbox worker,
`SettlementPendingPromoterService` and `ParkedPayoutReconcilerService` keep settling work queued before a switch went
off. `Azoa:EnableSettlementOutboxWorker` is the existing lever for stopping in-flight settlement.

**Out of scope for these switches, owed to a follow-up slice:** `TaskEscrows` (fund, release, refund), the `Treasury`
admin routes, and the admin payout routes `{id}/process` and `{id}/cancel`.

Sponsorship is switched off pending counsel, not removed: the investor member class stays (see the track spec section 0).
`Azoa:EnforceFundingAuthorization` (default true) runs `FinancialAuthorizationPolicy.TryValidateFundingAuthorization`
inside `FundingIntentService.CreateCheckoutAsync` on the unsaved intent, after the sponsor and owner readiness reads
and the declared-rate read (which may call the node) and before any row is written or exchange is sent. It needs exactly
one current `ARDA` ecosystem asset definition, the project's award asset definition and an effective
`ProjectTokenPolicy`; nothing in code creates those rows yet, so until a later slice seeds them every sponsorship is
refused (`definite`, nothing written). Setting it false restores today's behaviour.

## Handoff attempts

**AZOA does not deduplicate handoff begins.** AZOA `Services/Auth/MemberHandoffService.cs:62-68` mints a new handoff
for every create (the `Idempotency-Key` header is never read; `Controllers/MemberHandoffController.cs` has no handling),
and `Providers/Stores/Surreal/SurrealMemberHandoffStore.cs:44-45` never supersedes older pending ones, so each lives its
full 72 h. Against the real node a bare begin makes exactly one new handoff, and an id-carrying begin makes none (live
handoff: resent) or one (dead handoff: restarted).

What protects against duplicates is therefore the page sending the request id it saved: begin or resend WITH an id reads
that handoff first, returns an approved one untouched (approved is final), resends a live one, and creates a new one
only when it is declined or past its deadline plus a 2 minute leeway. A reference that is unknown or not the member's
answers 404 ("That setup request is no longer valid. Start again."); the page keys on that to drop its saved id.

The per-attempt key chain (`ardanova-handoff:<subject>:first`, then `...:after:<previousRequestId>`) and the walk (at
most 8 restarts, 2 AZOA calls each) are dormant future-proofing: if AZOA ever replays keys, a replayed dead handoff is
walked past and the page continues from the last id; today the first step creates a fresh handoff and returns. Every
handoff reached must name the member's avatar. A handoff for an already-claimed member is AZOA's re-consent flow
(ownership `claimed`), so begin is not refused for claimed members.

Rate limits (`API/Middleware/AGENTS.md` section Rate limiting): a bare begin, which always creates a handoff, has
`account-handoff-begin` (3 per hour per member); resend has `account-handoff` (6 per minute). A resend carrying a dead id
also creates one handoff and is NOT counted against the begin budget (the service cannot tell the limiter in advance);
it is bounded by the 6 per minute budget, by needing a dead id, and by AZOA's own `financial` limiter. The real fix is
AZOA superseding older pending handoffs.

Setup refusals and eligibility: a begin for a member with an unverified email or no bound AZOA avatar (`azoaAvatarId`,
persisted only when an AZOA status/ensure read reports identity ready) is refused before any AZOA call as `Forbidden`
carrying the local code `ARDANOVA_SETUP_REQUIRED`, which `MoneyRefusal` maps to `setup_required`. The message is a plain
sentence: the code travels in `code`, never as a `KYC_FORBIDDEN:` prefix and never with a path. `GET handoff/eligibility`
reports `{ eligible, setupStep: email|account }` from the same private predicate (`SetupStepFor`) so the page can show the
next step instead of a button the server would refuse. The limiter runs before the service and cannot be moved behind this
check, so a refused begin still spends the begin budget; the page prevents that by not offering the button. A direct API
caller can still spend its own budget. The 429's `Retry-After` is not carried through the BFF today, so the page words
the wait from which call was refused (begin: about an hour, resend: a minute).

Follow-up (not built): the schema slice's `AccountHandoffAttempt` table is not on main yet. Once it is, a bare begin
should start from the member's latest stored attempt instead of walking from `:first`; that removes the residual case
where a client with more than four dead attempts must pass its saved request id to continue.

## Economy state

`EconomyStateProvider` / `EconomyStateResolution` (`EconomyState.cs`) decide what /health and /ready may call the economy:
`simulated`, `testnet`, `live` (or `disabled` when no value rail is on). `Azoa:Mode` is only a label, so the answer comes
from what the node REPORTS combined with ArdaNova's own settings, and the safer state always wins.

What the node exposes (AZOA `Controllers/NetworkController.cs:26-68`, public GET `/api/network`): `defaultNetwork` and, per
network, `algorand.isEnabled`. It does NOT say whether `Blockchain:Mode` is Simulated or Live (`BlockchainProviderFactory.cs`
`IsSimulatedMode` is internal; `/health` only reports mode when real-value bridging is armed). The one observable proof of a
non-simulated chain is the tenant custody capabilities (`/api/tenant/custodial-accounts/capabilities`): AZOA's
`CustodyModeResolver` makes `Platform`/`Node` custody available only when `Blockchain:Mode` is not Simulated. So:
`ChainProvenLive` = custodial accounts enabled AND capabilities say `custodyMode` Platform/Node AND `custodyAvailable`.
Anything else is "cannot prove live", which is simulated.

Tolerant reader of `blockchainMode` (newer nodes add it to `/api/network`; values `simulated` | `live`, the mode the node's chain
path actually executes with): when the field is present it is the authority and custody is not consulted -- `live` (after
trim/lower-casing) proves live, `simulated` and ANY other word or JSON type deny (deny by default). When the field is ABSENT
(older node) the custody inference above applies unchanged, so this reader is safe to deploy before the node change.
`/ready` `checks.economy.nodeBlockchainMode` echoes the observed word (null when absent).

Production guard on the observed state: `ThrowIfNotLiveInProduction` reads configuration only, so a testnet node under
`Azoa:Mode=Live` passed it. It protects Production from serving value paths that are not real. `EconomyStateResolution.ThrowIfTestNetworkInProduction`
(called at boot after the first observation) refuses to start when the OBSERVED state is `testnet` AND `Azoa:Mode=Live` (a deployment claiming real value on a test network).
A practice deployment (`Azoa:Mode` not Live) on the real testnet is intended and boots. Deliberately narrow: an unreadable or simulated node is logged Critical (existing guard rail),
not a crash, because booting must not depend on the node being reachable at that instant.

Rule (`EconomyStateResolution.Resolve`): simulated unless the node proves a live chain; `testnet` needs live chain + default
network devnet/testnet + algorand enabled there + mainnet explicitly off, and either `Azoa:Mode` not Live (practice on the real
testnet: `economy: testnet`, `network: algorand-testnet`, no mismatch) or `Azoa:Mode=Live` + a chain-backed provider; `live`
needs live chain + default `mainnet` with mainnet enabled + the same settings. Label Live without proof, an unreadable node
(2.5 s budget, 10 s cache, single flight), contradictory network flags, or settings that say simulated while the node is live
all report simulated with `mismatch: true` (except: unreadable or unproven while the label is simulated is no mismatch).
`Algorand:Provider=Azoa` alone is delegation, not a claim, so it never raises a mismatch.

Logging: Warning once per change of (economy, mismatch, reason) for a mismatch, Information for other changes; the startup
guard in Program.cs logs Critical when `Azoa:Mode=Live` is not backed by the node and keeps serving. Deprecated /ready fields
`nodeValueMovesAreReal`, `chainValueMovesAreReal`, `partiallyReal` now mean "observed live mainnet" (remove next release).

## Verification provenance (AZOA is the single source of truth for KYC and KYB)

ArdaNova never decides who is verified; the node does, and ArdaNova reads its verdict. `GET .../custodial-accounts/{subject}` carries
`verification: { status, level, source, verifiedAt, expiresAt, attestedInTestPosture } | null` and `GET /api/tenant/business-verification`
carries `source` and `attestedInTestPosture` (node `docs/TENANT-CUSTODIAL-ONBOARDING.md`, "Verification provenance").

- **Tolerant reader** (`AzoaVerificationReader`): an absent or null block is "no verdict". A block that is present and not exactly the
  documented shape (unknown `source`, unknown `status`, non-string, bad date, non-boolean flag) fails the whole status read as a
  Conflict, so a value gate reports "could not confirm" and never reads it as ready. A missing `attestedInTestPosture` reads false.
  The KYB reader additionally requires `source` and `verified`; a body without them is a failure.
- **KYB route.** `/api/tenant/business-verification` is allowed to the custody credential by `AzoaNodeRoutePolicy.IsBusinessVerificationPath`
  (read-only, exact path). It is read only when the economy is not practice (below), so the live simulated deployment makes no extra call.
- **Posture** (`EconomyStateVerificationPosture.IsPractice`): practice only when the node was READ, `Azoa:Mode` is not Live, and the node
  says either `blockchainMode` exactly `simulated` (not proven live) OR exactly `live` on `defaultNetwork` devnet/testnet with mainnet not
  enabled (the real Algorand testnet; owner decision 2026-12-02). Mainnet, a missing network on a live node, a missing or unrecognised mode
  and an unreadable node are NOT practice, so an attested verdict never passes on mainnet. /health reports `economy: testnet` for the same state. `Disabled` is
  NOT practice either: it only says no rail is switched on, it does not prove cash-out, payout or on-ramp switches are off, and with custody off no
  member status can be read, so the attested rule is never reached there. ArdaNova holds no Stripe credentials; the fiat rails are the node's, and
  its posture is that `blockchainMode`. `Algorand:Provider=Azoa` is delegation, not a claim, so it is not read. A node that omits `blockchainMode`
  therefore makes attested verdicts unusable (fail closed).
- **The rule** (`AzoaValueEligibilityService.RequireReadyAsync`): when the member's verdict `source` is `operator-attested`, or the tenant's
  KYB `source` is, and the economy is not practice, refuse with code `TEST_VERIFICATION` (`test_verification` on money routes). It runs
  before the readiness check so a member whose attestation the node already dropped hears why instead of "finish setup". Outside practice a
  ready status without vendor provenance (an absent block) is "could not confirm" (409), and the tenant business must be verified, APPROVED and
  unexpired (else `KYB_REQUIRED`) before its source is looked at. `KycGateService.RequireProAsync` applies the same source and posture rule. The node stays the
  primary enforcer (an attested verdict is dropped in a real-value posture); this is the re-check.
- **Display cache.** `User.azoaStatusCheckedAt` is written at most once a minute per member (not on every gate read). The member status read
  reports `verificationSource`, `verifiedAt`, `checkedAt`, `isTestVerification`, `stale`; `stale` is true only for the last-known fallback
  (`GetDisplayStatusAsync`, node unreachable) when the stored time is older than `Azoa:StatusStaleAfterMinutes` (default 10).
  `verificationLevel` stays a display cache: an attested approval promotes it only while `attestedInTestPosture` is true.
