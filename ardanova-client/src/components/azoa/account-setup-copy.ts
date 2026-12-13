/** Plain copy for account-setup and identity-verification failures; the node's own wording never renders. */
import {
  describeQueryError,
  isOperatorMessage,
  readErrorCode,
} from "~/components/ui/query-error-copy";

export const ACCOUNT_SETUP_NOT_OPEN =
  "Account setup is not open yet. Nothing about your account has changed. Check back later.";
export const ACCOUNT_STATUS_UNREADABLE =
  "We couldn't check your account setup right now. Nothing changed. Use Check status to try again.";
export const ACCOUNT_SETUP_START_FAILED =
  "Account setup could not be started. Nothing changed. Try again in a moment.";
export const ACCOUNT_SETUP_START_NOT_OPEN =
  "Account setup could not be started because it is not open yet. Nothing changed.";

export interface AccountSetupNotice {
  /** False when the status read already proved setup cannot start, so the button is not offered. */
  setupOpen: boolean;
  statusMessage: string | null;
  ensureMessage: string | null;
}

/** Plain-copy verdict for a failed status read / setup attempt; the node's own wording never renders. */
export function describeAccountSetupNotice({
  statusError,
  statusErrorCode,
  ensureError,
}: {
  statusError?: string | null;
  statusErrorCode?: string | null;
  ensureError?: string | null;
}): AccountSetupNotice {
  const notOpen =
    Boolean(statusError) &&
    (statusErrorCode === "PRECONDITION_FAILED" ||
      isOperatorMessage({ message: statusError }));
  return {
    setupOpen: !notOpen,
    statusMessage: notOpen
      ? ACCOUNT_SETUP_NOT_OPEN
      : statusError
        ? ACCOUNT_STATUS_UNREADABLE
        : null,
    ensureMessage: !ensureError
      ? null
      : isOperatorMessage({ message: ensureError })
        ? ACCOUNT_SETUP_START_NOT_OPEN
        : ACCOUNT_SETUP_START_FAILED,
  };
}

export const IDENTITY_VERIFICATION_NOT_OPEN =
  "Identity verification isn't open yet. Nothing about your account has changed.";
export const IDENTITY_VERIFICATION_FINISH_SETUP =
  "Finish account setup first, then verify your identity. Nothing changed.";
export const IDENTITY_VERIFICATION_START_FAILED =
  "We couldn't start identity verification. Nothing changed. Try again in a moment.";
export const IDENTITY_VERIFICATION_TEST_MODE =
  "Verification runs in test mode here, so there is no link to open. Refresh to see your status.";

/** Member sentence for a refused KYC start; the server's own wording (any status, 409 included) never renders. */
export function describeBeginKycRefusal(error: unknown): string {
  if (
    readErrorCode(error) === "PRECONDITION_FAILED" ||
    isOperatorMessage(error)
  )
    return IDENTITY_VERIFICATION_NOT_OPEN;
  switch (readErrorCode(error)) {
    case "NOT_FOUND":
    case "CONFLICT":
    case "FORBIDDEN":
      return IDENTITY_VERIFICATION_FINISH_SETUP;
    case "UNAUTHORIZED":
      return "Your session has ended. Sign in again, then retry.";
    case "TOO_MANY_REQUESTS":
      return "Too many requests in a short time. Wait a moment, then retry.";
    default:
      return IDENTITY_VERIFICATION_START_FAILED;
  }
}

/** Plain copy for the identity-verification problem box, or null when there is nothing to report. */
export function describeIdentityVerificationProblem({
  beginKycError,
  capabilitiesError,
  kycReady,
}: {
  beginKycError?: unknown;
  capabilitiesError?: unknown;
  kycReady?: boolean;
}): string | null {
  const notOpen = (error: unknown) =>
    readErrorCode(error) === "PRECONDITION_FAILED" || isOperatorMessage(error);
  if (beginKycError) return describeBeginKycRefusal(beginKycError);
  if (capabilitiesError) {
    return notOpen(capabilitiesError)
      ? IDENTITY_VERIFICATION_NOT_OPEN
      : `We couldn't check whether identity verification is open. ${describeQueryError(capabilitiesError).explanation}`;
  }
  return kycReady ? null : IDENTITY_VERIFICATION_NOT_OPEN;
}
