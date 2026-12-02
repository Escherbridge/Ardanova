import type { ProviderDeferralEntry } from "./contracts";

export const GENERIC_DEFERRAL_MESSAGE =
  "Part of the payments service isn't available yet. Nothing is wrong with your account.";

/** Operator reason code -> member sentence. Codes never reach the screen. */
export const DEFERRAL_MESSAGE: Record<string, string> = {
  AZOA_NODE_TRANSPORT_UNCONFIGURED:
    "Payments aren't connected yet. Check back later.",
  IDENTOMAT_VENDOR_CREDENTIALS_PENDING:
    "Identity verification isn't available yet. Check back later.",
  IDENTOMAT_CLIENT_NOT_IMPLEMENTED:
    "Identity verification isn't available yet. Check back later.",
  LIVE_BANK_PAYOUT_CREDENTIALS_PENDING:
    "Bank payouts aren't available yet. Check back later.",
  COMMERCIAL_LINK_SIGNING_KEY_FALLBACK:
    "Secure links are running in a limited mode for now.",
};

/** Node `unavailableReason` codes (and the operator codes above) -> member sentence. */
export const UNAVAILABLE_REASON_MESSAGE: Record<string, string> = {
  ...DEFERRAL_MESSAGE,
  SELECTION_REQUIRED:
    "Choose how you want to pay or get paid in Account setup, then continue.",
  AZOA_ACCOUNT_NOT_READY: "Finish your AZOA account setup to continue.",
  AZOA_SETTLEMENT_ROUTE_UNAVAILABLE:
    "Payments aren't available for your account right now. Check back later.",
};

export const GENERIC_UNAVAILABLE_MESSAGE =
  "Payments aren't available for your account right now. Check back later.";

/** Member sentence for any non-empty `unavailableReason`; unknown codes and free text never print. */
export function describeUnavailableReason(reason: string): string {
  return Object.hasOwn(UNAVAILABLE_REASON_MESSAGE, reason)
    ? UNAVAILABLE_REASON_MESSAGE[reason]
    : GENERIC_UNAVAILABLE_MESSAGE;
}

/** Plain sentence for a deferral; an unknown or missing code gets the generic one, never the raw text. */
export function describeDeferral(
  entry: Pick<ProviderDeferralEntry, "reasonCode">,
): string {
  return Object.hasOwn(DEFERRAL_MESSAGE, entry.reasonCode)
    ? DEFERRAL_MESSAGE[entry.reasonCode]
    : GENERIC_DEFERRAL_MESSAGE;
}

/** One notice per distinct sentence, still-open deferrals only. */
export function memberDeferralNotices(
  entries: readonly ProviderDeferralEntry[],
): string[] {
  return [
    ...new Set(
      entries
        .filter((entry) => entry.status === "deferred")
        .map(describeDeferral),
    ),
  ];
}
