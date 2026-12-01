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
