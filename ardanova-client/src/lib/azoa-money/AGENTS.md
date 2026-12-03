# Host money integration

`azoa-sdk/money` and `azoa-sdk/react` own the money workflows. ArdaNova supplies authenticated tRPC transport, runtime allowlist projection, durable subject-scoped storage, redirect policy and visual slots. No AZOA bearer or first-party node session enters this tier.

All amounts cross the seam as safe integer minor units. Sales use exact ARDA base units from the durable quote/record, never the USD reference or a floating legacy amount. Whole project units use decimal count zero. The backend prices and authorizes every sale.

An empty or malformed successful response is unconfirmed. Keep request keys across lost replies, consent failure and reload; no local discard proves that a cash-out or sale did not happen. The required checkout, cash-out and quote-bound sale void methods forward explicit server void-or-reveal responses. Only an atomic absent-key tombstone permits forgetting an unresolved key; a revealed named record acknowledges the admitted request. A named immutable terminal sale/cash-out record is evidence; a status code or missing record is not.

Checkout lifecycle values must match the SDK state machine; unknown values stay unconfirmed. A consent revocation receipt requires the server's timestamp. The BFF may return a null timestamp when permission was already absent; do not manufacture a dated receipt from that response. Read account status separately for current permission.

`ArdaConsentStatus` refreshes the shared account read once after a refused revocation action, including the absent-timestamp case. A fresh `consent:none` read renders permission inactive for either ownership mode. A failed read does not trigger another read automatically; the explicit Check permission action permits recovery.

The ownership gate creates only metadata-bound handoffs. `operator_stub` means delivery is pending, never that an email was sent. Raw claim links are visible only to the node operator and recipient, and payout setup uses the member's first-party session on the hosted node. A successful permission grant does not prove the bank destination is ready; the withdrawal read checks it afterward.

SDK 0.6 production imports require publication and a Linux-regenerated lockfile before deployment. Verification may overlay a reviewed built package in an isolated checkout only. Do not add vendor fallbacks or claim unpublished package adoption.

Every host request carries `expectedSubject` as a session continuity guard. The tRPC procedure compares it with the authenticated subject and never forwards it as business identity. Provider cleanup retires its host callbacks before a queued Web Lock can send for a different browser session. Strict SDK and legacy-storage reads distinguish a missing slot from an unreadable prior request; migration cannot overwrite corrupt data.

## Contract drift check

`commercial-primitives.v1.json` here is a vendored copy of `contracts/azoa-upstream/contracts/commercial-primitives.v1.json`. `shared-contract-parity.test.ts` compares the two (parsed, so formatting may differ). Without the submodule the drift test is skipped, never passed; when `REQUIRE_AZOA_UPSTREAM=1` or `CI=true`, a separate test fails instead. The `validate-client` job sets `REQUIRE_AZOA_UPSTREAM` and checks out with `submodules: true` (the AZOA repo is public, so no token). Locally: `git submodule update --init contracts/azoa-upstream`. On drift, copy the upstream file over the vendored one in the same change as the Zod updates.

## Setup-needed vs unavailable

The SDK's `deriveAccountGate` maps any not-ready account with `!identityReady || !kycReady` to `unavailable` and ignores `unavailableReason`, so a member with no AZOA account saw "Payments are not available for your account right now." The SDK cannot be patched here and `messages.gate` is keyed by gate, so it cannot tell the cases apart. `ArdaMoneyGate` (`money-gate.tsx`) wraps `MoneyGate`: gate `unavailable` + successful read + `!ready` + no `unavailableReason` shows the one missing step (`setup-step.ts`: verify identity, link AZOA account, wallet not ready, set up payout account) and no extra control (the page's existing "Account setup" link, and cash-out's secure-setup step, are the action). A present `unavailableReason`, a refused read, or no account object still falls through to the SDK (the reason, the refusal text, or the not-available sentence). Ideal SDK fix: derive `setup` when `!ready && !unavailableReason`.

Handoff begin (`access-step.tsx`): the page reads `money.handoffEligibility` (same predicate the server enforces); an incomplete member sees the next step and the verification link instead of "Continue secure setup", so no begin is spent. A failed read leaves the button enabled (the server still enforces). A refusal sentence is shown only through `memberSentence`, which drops a `CODE:` prefix and refuses any text with a raw path (older servers sent both). A 429 is worded by call (begin: about an hour, resend: a minute) and that button stays disabled for the same window in this page view.

Access links: no client screen mints one (`money.mintAccessLink` is removed; the contract schemas stay as the server mirror) because no `/access/*` page exists and ArdaNova is the KYB tenant, so members work inside its flows. The only link the access step offers is the node's own `handoff.signedAccessUrl` (validated by `safeAccessHref`); the verification card's "Open verification" uses only the vendor's `verificationUrl`. Server rules: `ArdaNova.Application/Services/Implementations/AGENTS.md` §Access links.

## Member wording for verification

`verification-status.ts` is the one table from the node's identity statuses (Unknown, Pending, PendingVendorCredentials, UnderReview, Approved, Rejected; anything else is neutral) to a plain sentence, label and action. It also feeds the SDK's own `messages.kycStatus` / `kycStatusLabel` (provider.tsx), and `IdentityVerification` replaces the SDK's `IdentomatVerificationRide`, which printed the vendor name, the enum and the node's `deferredReason` code. `PendingVendorCredentials` means the identity provider is not connected: an operator condition, so the sentence says it is unavailable and no Start/Continue action is offered (`ArdaMoneyGate` and `VerificationSteps` both skip the SDK's `KycStep`). Never print `deferredReason`, `unavailableReason` or a status value as member text.

A custodial member (`ownership: "custodial"`) does not see the "Secure account access" handoff step on `/settings/verification` until they press "I already have an AZOA account" (`HandoffStepUnlessCustodial` in `screens.tsx`).

One verification link per screen: the access step gives the next step in words only; the page's "Account setup" link (below the gate) is the single link.

## Verification page and return page

The card on `/settings/verification` (`identity-verification.tsx`) shows one of six member states from `describeMemberVerification` (`verification-status.ts`): Not started, In progress, Verified, Test verification, Needs attention, Couldn't confirm right now. The primary "Verify your identity" (replaced by the sentence "Identity verification isn't open yet." when the vendor is unavailable) runs the existing identity-session start; "I already have an AZOA account" begins the same member handoff (`createHandoff`) and sends the browser to the node link (no mode parameter exists in the contract; the node page offers the sign-in). The page reads `money.verificationRead` (same `GET status`, separate schema so the SDK path is untouched): "Test verification" shows on `isTestVerification`; "as of" shows `checkedAt`, marked out of date after ten minutes by the clock (`isVerificationStale`), with Refresh as the recovery. A node reason (`unavailableReason`) is never shown. The card state comes from the account read (`resolveMemberVerificationInput`): a named status wins over the vendor session and over any reason (wallet readiness is account setup, not verification); only a failed read is "Couldn't confirm right now". An unavailable vendor (account, read or session says PendingVendorCredentials) leaves the member "Not started": the start action is replaced by that sentence, "I already have an AZOA account" (member handoff) stays enabled.

`link-return.tsx` is mounted on `/portfolio/withdraw`, the node's fixed return URL. It reads `link_code` once, strips it with `history.replaceState` before anything else, holds it only in a ref, and posts it once through `money.confirmAzoaLink` (input is the code alone; the session is the subject, so no member id is sent). Signed out: the code is dropped unsent and the member is sent to sign-in with a callback that does not carry it. The BFF reduces every refusal to the closed `LINK_REFUSALS` set; `LINK_REFUSAL_COPY` maps each to a sentence and a recovery link. Never store, render or log the code.

## Operator deferrals (`deferral-copy.ts`)

`money.deferrals` rows carry operator codes (`LIVE_BANK_PAYOUT_CREDENTIALS_PENDING`, provider names). The SDK panel prints provider, capability and code verbatim, so `CommercialCenter` passes it no deferrals and renders `memberDeferralNotices` instead: a closed code-to-sentence table, unknown code gets the generic sentence, never the raw text. The Alert slot wraps long text (`break-words`) so a notice cannot widen the page at 375px.
