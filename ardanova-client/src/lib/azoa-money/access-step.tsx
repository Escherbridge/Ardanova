"use client";
import { useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useSession } from "next-auth/react";
import { useCustodialAccount, useMoneyContext } from "azoa-sdk/react";
import { api } from "~/trpc/react";
import { Button } from "~/components/ui/button";
import { moneyCodeOf } from "~/lib/commerce/money-refusal";
import {
  handoffSchema,
  type MemberHandoff,
  type SignedAccessLink,
} from "./contracts";

export const VERIFICATION_PATH = "/settings/verification";
const SETUP_FIRST_TEXT =
  "Finish account setup first: verify your email and complete your profile.";
const NOT_STARTED_TEXT = "Setup could not be started. Try again in a moment.";
const UNCONFIRMED_TEXT =
  "Setup could not be confirmed. Keep the current reference and check again.";

export type StepErrorSource = "begin" | "resend" | "status" | "mint";

/** The wait the limiter imposes: begin is 3 per hour, resend 6 per minute (API/Middleware/AGENTS.md). */
const RATE_LIMIT_TEXT: Partial<Record<StepErrorSource, string>> = {
  begin: "Too many setup attempts. Wait about an hour before trying again.",
  resend: "Too many new links requested. Wait a minute before asking again.",
};
const RATE_LIMIT_WAIT_MS = { begin: 60 * 60 * 1000, resend: 60 * 1000 };
const EMAIL_STEP_TEXT = "Verify your email address first, then continue here.";

/** True for the limiter's 429, which the BFF carries as the tRPC code. */
export function isRateLimited(error: unknown): boolean {
  return (
    typeof error === "object" &&
    error !== null &&
    (error as { data?: { code?: unknown } }).data?.code === "TOO_MANY_REQUESTS"
  );
}

/** A server sentence fit for a member: no CODE: prefix and no raw path (older servers sent both); else null. */
export function memberSentence(text: string | null): string | null {
  const stripped = text?.replace(/^[A-Z][A-Z0-9_]{2,63}:\s*/u, "").trim();
  return stripped && !/(^|\s)\/[\w-]+/u.test(stripped) ? stripped : null;
}

/** Member line for a failed step call, chosen by typed money code, never one sentence for all (see AGENTS.md section Setup-needed vs unavailable). */
export function describeStepError(
  error: unknown,
  source: StepErrorSource,
  hasReference: boolean,
): { message: string; needsSetup: boolean } {
  const limitText = RATE_LIMIT_TEXT[source];
  if (limitText && isRateLimited(error))
    return { message: limitText, needsSetup: false };
  const code = moneyCodeOf(error);
  const serverText = memberSentence(
    error instanceof Error &&
      error.message.length > 0 &&
      error.message.length <= 200
      ? error.message
      : null,
  );
  // Until the backend labels the refusal setup_required, a handoff refusal arrives as kyb_required.
  if (code === "setup_required")
    return { message: serverText ?? SETUP_FIRST_TEXT, needsSetup: true };
  if (code === "kyb_required" && source === "begin")
    return { message: SETUP_FIRST_TEXT, needsSetup: true };
  if (code === "account_holder_required")
    return {
      message: "Continue account access on the secure account page.",
      needsSetup: false,
    };
  if (code === "payments_not_configured")
    return {
      message: "Account setup isn't available here yet.",
      needsSetup: false,
    };
  if (code === "unauthenticated")
    return { message: "Sign in again to continue.", needsSetup: false };
  // Only an unconfirmed (or uncoded) outcome with a saved reference says "keep the reference".
  if ((code === "unconfirmed" || code === null) && hasReference)
    return { message: UNCONFIRMED_TEXT, needsSetup: false };
  // Any other coded refusal is a definite answer, not an unconfirmed outcome.
  if (code !== null && hasReference)
    return {
      message:
        "That could not be done right now. Your saved reference stays; check again shortly.",
      needsSetup: false,
    };
  if (source === "mint")
    return {
      message: "The access link could not be created. Try again in a moment.",
      needsSetup: false,
    };
  return { message: NOT_STARTED_TEXT, needsSetup: false };
}

function safeAccessHref(value: string | null | undefined): string | null {
  if (typeof value !== "string") return null;
  const trimmed = value.trim();
  if (!trimmed) return null;
  if (trimmed.startsWith("/") && !trimmed.startsWith("//")) return trimmed;
  try {
    const parsed = new URL(trimmed);
    if (parsed.username || parsed.password) return null;
    if (parsed.protocol === "https:") return parsed.href;
    if (
      parsed.protocol === "http:" &&
      (parsed.hostname === "localhost" ||
        parsed.hostname === "127.0.0.1" ||
        parsed.hostname === "[::1]")
    ) {
      return parsed.href;
    }
    return null;
  } catch {
    return null;
  }
}

/** Same slack the server allows before calling a pending handoff expired. */
export const HANDOFF_EXPIRY_LEEWAY_MS = 2 * 60 * 1000;
/** Restarts the page continues on its own before asking the member to click again. */
export const MAX_AUTOMATIC_CONTINUES = 3;

/** Declined, or pending past its deadline plus leeway: the next step is a restart, not a wait. */
export function handoffIsRestartable(
  handoff: Pick<MemberHandoff, "status" | "expiresAt">,
  now: number,
): boolean {
  return (
    handoff.status === "declined" ||
    (handoff.status === "pending" &&
      Date.parse(handoff.expiresAt) + HANDOFF_EXPIRY_LEEWAY_MS <= now)
  );
}

const INVALID_REFERENCE_TEXT =
  "That setup request is no longer valid. Start again.";

/** The server answers 404 when a saved request id is unknown or not this member's; nothing else means that. */
export function isInvalidReference(error: unknown): boolean {
  return (
    typeof error === "object" &&
    error !== null &&
    (error as { data?: { code?: unknown } }).data?.code === "NOT_FOUND"
  );
}

export function AccountAccessStep({
  payout = false,
  onApproved,
}: {
  payout?: boolean;
  onApproved?: () => void;
}) {
  const { keyStore } = useMoneyContext();
  const { data: session } = useSession();
  const expectedSubject = session?.user?.id ?? "";
  const account = useCustodialAccount();
  const accountRef = useRef(account);
  accountRef.current = account;
  const [requestId, setRequestId] = useState<string | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  useEffect(() => {
    try {
      const saved = keyStore.read("member-handoff");
      if (saved && /^[A-Za-z0-9-]{1,128}$/u.test(saved)) setRequestId(saved);
    } catch {
      setProblem(
        "The setup reference could not be read. Try again before continuing.",
      );
    }
  }, [keyStore]);
  const automaticContinues = useRef(0);
  const accept = (value: MemberHandoff | undefined) => {
    // An empty or malformed success is a failure, never a no-op.
    if (!handoffSchema.shape.requestId.safeParse(value?.requestId).success) {
      setProblem(NOT_STARTED_TEXT);
      return;
    }
    if (!value) return;
    try {
      keyStore.write("member-handoff", value.requestId);
      setRequestId(value.requestId);
      setProblem(null);
    } catch {
      setProblem(
        "The setup reference could not be saved. Check setup status before starting again.",
      );
      return;
    }
    // A restart that came back dead continues from its id, a few times at most.
    if (
      handoffIsRestartable(value, Date.now()) &&
      automaticContinues.current < MAX_AUTOMATIC_CONTINUES
    ) {
      automaticContinues.current += 1;
      resend.mutate({ id: value.requestId, expectedSubject });
    }
  };
  // A refused saved id would be re-sent forever: drop it and return to the start state.
  const dropInvalidReference = (error: unknown) => {
    if (!isInvalidReference(error)) return;
    try {
      keyStore.remove("member-handoff");
    } catch {
      // the in-memory reset below still lets the member begin again
    }
    setRequestId(null);
    setProblem(INVALID_REFERENCE_TEXT);
  };
  const begin = api.money.createHandoff.useMutation({ onSuccess: accept });
  const eligibility = api.money.handoffEligibility.useQuery(
    { expectedSubject },
    { enabled: Boolean(expectedSubject), retry: false },
  );
  const resend = api.money.resendHandoff.useMutation({
    onSuccess: accept,
    onError: dropInvalidReference,
  });
  const beginLimited = isRateLimited(begin.error);
  const resendLimited = isRateLimited(resend.error);
  // A refused begin or resend stays disabled for its window, then this page view may try again.
  const resetBegin = begin.reset;
  const resetResend = resend.reset;
  useEffect(() => {
    if (!beginLimited) return;
    const timer = setTimeout(resetBegin, RATE_LIMIT_WAIT_MS.begin);
    return () => clearTimeout(timer);
  }, [beginLimited, resetBegin]);
  useEffect(() => {
    if (!resendLimited) return;
    const timer = setTimeout(resetResend, RATE_LIMIT_WAIT_MS.resend);
    return () => clearTimeout(timer);
  }, [resendLimited, resetResend]);
  const [mintedLink, setMintedLink] = useState<SignedAccessLink | null>(null);
  const [copiedUrl, setCopiedUrl] = useState(false);
  const mintAccessLink = api.money.mintAccessLink.useMutation({
    onSuccess: (link) => {
      setMintedLink(link);
      setCopiedUrl(false);
    },
  });
  const status = api.money.getHandoff.useQuery(
    { id: requestId ?? "", expectedSubject },
    {
      enabled: Boolean(requestId),
      retry: false,
      refetchInterval: (query) =>
        query.state.data?.status === "pending" ||
        query.state.data?.status === "approving"
          ? 5000
          : false,
    },
  );
  const statusError = status.error;
  useEffect(() => {
    if (requestId && statusError) dropInvalidReference(statusError);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [statusError, requestId]);
  const stage = status.data?.status;
  const expired = Boolean(
    status.data && handoffIsRestartable(status.data, Date.now()),
  );
  const finishing = Boolean(
    stage === "pending" &&
      status.data &&
      !expired &&
      Date.parse(status.data.expiresAt) <= Date.now(),
  );
  useEffect(() => {
    if (stage === "approved") {
      void accountRef.current.refresh();
      onApproved?.();
    }
  }, [stage, onApproved]);
  const needsConsent = account.gate === "revoked";
  if (!payout && !needsConsent && !requestId) return null;
  if (account.gate === "loading")
    return <p role="status">Checking account access.</p>;
  const busy = begin.isPending || resend.isPending || mintAccessLink.isPending;
  const safeDirectUrl = safeAccessHref(
    mintedLink?.signedUrl ?? status.data?.signedAccessUrl,
  );
  const handleCopyAccessUrl = async (url: string) => {
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(url);
        setCopiedUrl(true);
      } catch {
        setCopiedUrl(false);
      }
    }
  };
  const hasReference = Boolean(requestId);
  const failure = problem
    ? { message: problem, needsSetup: false }
    : begin.error
      ? describeStepError(begin.error, "begin", hasReference)
      : resend.error
        ? describeStepError(resend.error, "resend", hasReference)
        : mintAccessLink.error
          ? describeStepError(mintAccessLink.error, "mint", hasReference)
          : status.error
            ? describeStepError(status.error, "status", hasReference)
            : null;
  // An incomplete member setup shows its next step, not a button the server would refuse and count.
  const setupStep =
    eligibility.data?.eligible === false
      ? (eligibility.data.setupStep ?? "account")
      : null;
  const verificationHref =
    typeof window === "undefined"
      ? VERIFICATION_PATH
      : `${VERIFICATION_PATH}?returnTo=${encodeURIComponent(window.location.pathname)}`;
  return (
    <section
      className="border-border space-y-3 border p-5"
      aria-label="Secure account access"
    >
      <h2 className="font-mono text-lg font-semibold">Secure account access</h2>
      {requestId ? (
        <>
          <p role="status">
            {!status.data
              ? "Checking your access request."
              : stage === "approved"
                ? "Request approved. Current account access and your bank destination are checked separately."
                : finishing
                  ? "Finishing this access request. Check again in a moment."
                  : expired && stage === "pending"
                    ? "This access request expired. Start a new setup request."
                    : stage === "declined"
                      ? "Permission was declined. Review account status before continuing."
                      : "Your access link is saved. Open or copy a signed ride-along link below whenever you are ready."}
          </p>
          {status.data?.delivery === "operator_stub" && !safeDirectUrl ? (
            <p className="text-muted-foreground text-sm">
              Direct email dispatch is queued locally. Mint a signed ride-along
              link below for immediate secure access, and keep it private.
            </p>
          ) : null}
          {safeDirectUrl ? (
            <div className="border-border bg-muted/20 flex flex-wrap items-center gap-2 border p-3">
              <a
                href={safeDirectUrl}
                target="_blank"
                rel="noopener noreferrer"
                className="font-mono text-xs underline"
              >
                Open signed access link
              </a>
              <Button
                variant="outline"
                size="sm"
                onClick={() => void handleCopyAccessUrl(safeDirectUrl)}
              >
                {copiedUrl ? "Link copied" : "Copy link"}
              </Button>
              {mintedLink?.deferralStatus === "deferred_credentials" ? (
                <span className="text-muted-foreground font-mono text-xs">
                  Signed locally while vendor credentials finish provisioning
                </span>
              ) : null}
            </div>
          ) : null}
          {status.data ? (
            <p className="text-muted-foreground text-sm">
              Access request expires{" "}
              {new Date(status.data.expiresAt).toLocaleString()}.
            </p>
          ) : null}
          <div className="flex flex-wrap gap-2">
            {stage === "approved" ? null : (
              <Button
                variant="outline"
                disabled={
                  busy ||
                  finishing ||
                  resendLimited ||
                  (stage === "approving" && !expired)
                }
                onClick={() => {
                  automaticContinues.current = 0;
                  // Always carry the saved id: the server restarts from it and never duplicates a live handoff.
                  if (requestId)
                    resend.mutate({ id: requestId, expectedSubject });
                  else begin.mutate({ expectedSubject });
                }}
              >
                {expired || stage === "declined"
                  ? "Start new setup"
                  : "Request a new link"}
              </Button>
            )}
            <Button
              variant="outline"
              disabled={busy || !expectedSubject}
              onClick={() =>
                mintAccessLink.mutate({
                  expectedSubject,
                  scope: payout ? "cash_out" : "consent",
                  returnUrl:
                    typeof window !== "undefined"
                      ? window.location.pathname
                      : undefined,
                })
              }
            >
              Mint signed access link
            </Button>
            <Button
              variant="outline"
              disabled={status.isFetching}
              onClick={() => {
                void status.refetch();
                void account.refresh();
              }}
            >
              Check setup status
            </Button>
          </div>
        </>
      ) : (
        <>
          <p>
            Set up account access and your payout destination on the secure
            account page, or mint a scoped ride-along link directly from here.
          </p>
          <div className="flex flex-wrap gap-2">
            {setupStep ? (
              <div className="space-y-1">
                <p role="status">
                  {setupStep === "email" ? EMAIL_STEP_TEXT : SETUP_FIRST_TEXT}
                </p>
                <Link
                  className="inline-flex min-h-11 items-center underline"
                  href={verificationHref}
                >
                  Open account verification
                </Link>
              </div>
            ) : (
              <Button
                disabled={
                  busy ||
                  !account.account ||
                  eligibility.isPending ||
                  beginLimited
                }
                onClick={() => begin.mutate({ expectedSubject })}
              >
                Continue secure setup
              </Button>
            )}
            <Button
              variant="outline"
              disabled={busy || !expectedSubject}
              onClick={() =>
                mintAccessLink.mutate({
                  expectedSubject,
                  scope: payout ? "cash_out" : "consent",
                  returnUrl:
                    typeof window !== "undefined"
                      ? window.location.pathname
                      : undefined,
                })
              }
            >
              Mint signed access link
            </Button>
          </div>
          {safeDirectUrl ? (
            <div className="border-border bg-muted/20 flex flex-wrap items-center gap-2 border p-3">
              <a
                href={safeDirectUrl}
                target="_blank"
                rel="noopener noreferrer"
                className="font-mono text-xs underline"
              >
                Open signed access link
              </a>
              <Button
                variant="outline"
                size="sm"
                onClick={() => void handleCopyAccessUrl(safeDirectUrl)}
              >
                {copiedUrl ? "Link copied" : "Copy link"}
              </Button>
            </div>
          ) : null}
        </>
      )}
      {failure ? (
        <div role="alert" className="space-y-2">
          <p>{failure.message}</p>
          {failure.needsSetup ? (
            <Link
              className="inline-flex min-h-11 items-center underline"
              href={verificationHref}
            >
              Open account verification
            </Link>
          ) : null}
        </div>
      ) : null}
    </section>
  );
}
