import { safeExternalUrl } from "~/lib/utils";
import type { LinkRefusal } from "./contracts";
/** Identity-verification statuses the node can report (TenantKycStatus / Identomat session). */
export type VerificationAction = "start" | "resume" | "none";

export interface VerificationStatusCopy {
  sentence: string;
  label: string;
  action: VerificationAction;
}

export const VERIFICATION_UNAVAILABLE_SENTENCE =
  "Identity verification isn't available yet. Check back later.";

const COPY: Record<string, VerificationStatusCopy> = {
  Unknown: {
    sentence:
      "Verify your identity to add funds or cash out. It takes a few minutes.",
    label: "Not started",
    action: "start",
  },
  Pending: {
    sentence: "Your verification has started. Continue where you left off.",
    label: "In progress",
    action: "resume",
  },
  PendingVendorCredentials: {
    sentence: VERIFICATION_UNAVAILABLE_SENTENCE,
    label: "Not available yet",
    action: "none",
  },
  UnderReview: {
    sentence:
      "You're verified. A final review is open and nothing more is needed from you.",
    label: "Final review",
    action: "none",
  },
  Approved: {
    sentence: "Your identity is verified.",
    label: "Verified",
    action: "none",
  },
  Rejected: {
    sentence: "Your verification wasn't approved. You can try again.",
    label: "Not approved",
    action: "start",
  },
};

const NEUTRAL: VerificationStatusCopy = {
  sentence:
    "We can't show your verification status right now. Check again soon.",
  label: "Unavailable",
  action: "none",
};

/** Plain sentence, label and next step for any status; an unrecognised value is neutral, never echoed. */
export function describeVerificationStatus(
  status: string | null | undefined,
): VerificationStatusCopy {
  return (
    (status != null && Object.hasOwn(COPY, status)
      ? COPY[status]
      : undefined) ?? NEUTRAL
  );
}

/** SDK message tables built from the same copy so the SDK's own cards never print a code. */
export const verificationMessages = {
  kycStatus: Object.fromEntries(
    Object.entries(COPY).map(([status, copy]) => [status, copy.sentence]),
  ) as Record<
    | "Unknown"
    | "Pending"
    | "PendingVendorCredentials"
    | "Approved"
    | "Rejected"
    | "UnderReview",
    string
  >,
  kycStatusLabel: Object.fromEntries(
    Object.entries(COPY).map(([status, copy]) => [status, copy.label]),
  ) as Record<
    | "Unknown"
    | "Pending"
    | "PendingVendorCredentials"
    | "Approved"
    | "Rejected"
    | "UnderReview",
    string
  >,
};

/** The six states a member sees on /settings/verification. */
export type MemberVerificationState =
  | "not_started"
  | "in_progress"
  | "verified"
  | "test_verification"
  | "needs_attention"
  | "unconfirmed";

export interface MemberVerification {
  state: MemberVerificationState;
  label: string;
  sentence: string;
  action: VerificationAction;
}

export interface MemberVerificationInput {
  /** The node's identity status, already merged with the identity session's. */
  kycStatus: string | null | undefined;
  isTestVerification?: boolean | null;
  /** Only exactly "vendor" earns plain Verified; anything else is a test verification. */
  verificationSource?: string | null;
  /** The read failed, or the node could not answer and sent a reason. */
  unconfirmed?: boolean;
}

const MEMBER_LABELS: Record<MemberVerificationState, string> = {
  not_started: "Not started",
  in_progress: "In progress",
  verified: "Verified",
  test_verification: "Test verification",
  needs_attention: "Needs attention",
  unconfirmed: "Couldn't confirm right now",
};

const UNCONFIRMED_SENTENCE =
  "We can't show your verification status right now. Check again soon.";

function memberVerification(
  state: MemberVerificationState,
  sentence: string,
  action: VerificationAction,
): MemberVerification {
  return { state, label: MEMBER_LABELS[state], sentence, action };
}

export interface VerificationSources {
  /** `money.verificationRead`: the node's account-level answer. */
  read?: {
    kycStatus?: string | null;
    isTestVerification?: boolean | null;
    verificationSource?: string | null;
    unavailableReason?: string | null;
  } | null;
  /** The SDK account's kycStatus. */
  accountKycStatus?: string | null;
}

/**
 * Folds the three reads into one card input. The account read is authoritative whenever it names a
 * status; and a wallet-not-ready reason is not a failed read.
 */
export function resolveMemberVerificationInput({
  read,
  accountKycStatus,
}: VerificationSources): {
  input: MemberVerificationInput;
  providerNotConnected: boolean;
} {
  const readStatus = read?.kycStatus;
  const readDecides =
    Boolean(readStatus) &&
    readStatus !== "Unknown" &&
    readStatus !== "PendingVendorCredentials";
  const common = {
    isTestVerification: read?.isTestVerification,
    verificationSource: read?.verificationSource,
  };
  if (readDecides)
    return {
      input: { ...common, kycStatus: readStatus, unconfirmed: false },
      providerNotConnected: false,
    };
  const providerNotConnected =
    accountKycStatus === "PendingVendorCredentials" ||
    readStatus === "PendingVendorCredentials";
  return {
    providerNotConnected,
    input: {
      ...common,
      // An unavailable vendor leaves the member "not started": the link path still works.
      kycStatus: providerNotConnected
        ? "Unknown"
        : readStatus,
      // Only a failed read is unconfirmed; a node reason on an account with no status means not started.
      unconfirmed: !providerNotConnected && !read,
    },
  };
}

/** Label, sentence and next step for the one member-facing verification card. */
export function describeMemberVerification({
  kycStatus,
  isTestVerification,
  verificationSource,
  unconfirmed,
}: MemberVerificationInput): MemberVerification {
  if (unconfirmed)
    return memberVerification("unconfirmed", UNCONFIRMED_SENTENCE, "none");
  switch (kycStatus) {
    case "Approved":
      return isTestVerification || verificationSource !== "vendor"
        ? memberVerification(
            "test_verification",
            "Your account has a test verification. It works here but is not a real identity check.",
            "none",
          )
        : memberVerification("verified", "Your identity is verified.", "none");
    case "Unknown":
      return memberVerification(
        "not_started",
        "Verify your identity to add funds or cash out. It takes a few minutes.",
        "start",
      );
    case "Pending":
      return memberVerification(
        "in_progress",
        "Your verification has started. Continue where you left off.",
        "resume",
      );
    case "UnderReview":
      return memberVerification(
        "in_progress",
        "You're verified. A final review is open and nothing more is needed from you.",
        "none",
      );
    case "Rejected":
      return memberVerification(
        "needs_attention",
        "Your verification wasn't approved. You can try again.",
        "start",
      );
    case "PendingVendorCredentials":
      return memberVerification(
        "not_started",
        VERIFICATION_UNAVAILABLE_SENTENCE,
        "start",
      );
    default:
      return memberVerification("unconfirmed", UNCONFIRMED_SENTENCE, "none");
  }
}

/** A displayed status older than this is marked out of date. */
export const VERIFICATION_STALE_AFTER_MS = 10 * 60 * 1000;

/** True when the node's last answer (`checkedAt`) is older than ten minutes at `now`. */
export function isVerificationStale(
  checkedAt: string | null | undefined,
  now: number,
): boolean {
  const checked = checkedAt ? Date.parse(checkedAt) : Number.NaN;
  return !Number.isNaN(checked) && now - checked > VERIFICATION_STALE_AFTER_MS;
}

/** The next step offered under a refused link. */
export type LinkRecovery =
  | "start_again"
  | "sign_in"
  | "support"
  | "verify_email";

/** One plain sentence and next step per refusal; the browser never sees the raw code. */
export const LINK_REFUSAL_COPY: Record<
  LinkRefusal,
  { sentence: string; recovery: LinkRecovery }
> = {
  link_code_invalid: {
    sentence:
      "This link has expired or was already used. Start again from the beginning.",
    recovery: "start_again",
  },
  link_expired: {
    sentence:
      "This link took too long or the account changed. Start again from the beginning.",
    recovery: "start_again",
  },
  account_already_linked: {
    sentence:
      "That AZOA account is already connected to another ArdaNova member.",
    recovery: "support",
  },
  subject_already_linked: {
    sentence: "Your ArdaNova account is already connected to an AZOA account.",
    recovery: "support",
  },
  link_binding_mismatch: {
    sentence:
      "Your ArdaNova account is already tied to a different AZOA account. Contact support to change it.",
    recovery: "support",
  },
  custodial_state_present: {
    sentence:
      "Your ArdaNova account already holds funds or activity, so it cannot be connected to another AZOA account. Contact support.",
    recovery: "support",
  },
  operator_not_linkable: {
    sentence: "This kind of account cannot be connected to an AZOA account.",
    recovery: "support",
  },
  account_not_linkable: {
    sentence: "That AZOA account cannot be connected here.",
    recovery: "start_again",
  },
  link_refused: {
    sentence: "AZOA could not connect this account.",
    recovery: "start_again",
  },
  link_busy: {
    sentence: "AZOA is busy. Try again in a moment.",
    recovery: "start_again",
  },
  link_unavailable: {
    sentence: "Connecting an AZOA account is not available right now.",
    recovery: "start_again",
  },
  setup_required: {
    sentence:
      "Your email address isn't verified. Contact support to have it verified.",
    recovery: "verify_email",
  },
  unconfirmed: {
    sentence:
      "We could not finish connecting your account just now. Try again shortly.",
    recovery: "start_again",
  },
  unauthenticated: {
    sentence: "Sign in again, then start again from the beginning.",
    recovery: "sign_in",
  },
  rate_limited: {
    sentence: "Too many attempts. Wait a minute, then start again.",
    recovery: "start_again",
  },
};

/** The KYC redirect target: https only (http only for loopback outside production), and only what the node returned. */
export function safeKycRedirectUrl(
  value: unknown,
  { allowLoopbackHttp = process.env.NODE_ENV !== "production" } = {},
): string | null {
  const href = safeExternalUrl(value);
  if (!href) return null;
  const url = new URL(href);
  if (url.protocol === "https:") return href;
  const loopback = ["localhost", "127.0.0.1", "[::1]"].includes(url.hostname);
  return allowLoopbackHttp && loopback ? href : null;
}
