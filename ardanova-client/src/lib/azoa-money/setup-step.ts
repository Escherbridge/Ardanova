/** The one setup step a not-ready member is missing, in member words. */
export type SetupStep =
  | "verify_identity"
  | "link_account"
  | "wallet"
  | "payout";

export interface SetupStepInput {
  kycStatus: string;
  identityReady: boolean;
  kycReady: boolean;
  walletReady: boolean;
}

export const SETUP_STEP_MESSAGE: Record<SetupStep, string> = {
  verify_identity: "Verify your identity to continue.",
  link_account: "Link your AZOA account to continue.",
  wallet: "Your wallet isn't ready yet. Check back in a few minutes.",
  payout: "Set up your payout account to continue.",
};

/** First unmet step in order: identity, AZOA link, wallet, payout. An attested member skips the first. */
export function missingSetupStep(account: SetupStepInput): SetupStep {
  const attested =
    account.kycReady ||
    account.kycStatus === "Approved" ||
    account.kycStatus === "UnderReview";
  if (!attested) return "verify_identity";
  if (!account.identityReady) return "link_account";
  if (!account.walletReady) return "wallet";
  return "payout";
}

/** Member sentence naming the actual missing step. */
export function setupStepMessage(account: SetupStepInput): string {
  return SETUP_STEP_MESSAGE[missingSetupStep(account)];
}
