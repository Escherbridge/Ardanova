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
