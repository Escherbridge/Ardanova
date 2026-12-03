"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useParams, useRouter, useSearchParams } from "next/navigation";
import { useSession } from "next-auth/react";
import {
  AlertCircle,
  ArrowLeft,
  ArrowRight,
  Check,
  Clock,
  Loader2,
  Lock,
  Plus,
  ShieldCheck,
} from "lucide-react";

import { api } from "~/trpc/react";
import { Button } from "~/components/ui/button";
import { Card, CardContent } from "~/components/ui/card";
import { Checkbox } from "~/components/ui/checkbox";
import { Input } from "~/components/ui/input";
import { ConversionChain } from "~/components/equity/conversion-chain";
import { describeFundingError } from "~/lib/commerce/funding-intent-status";
import { moneyCodeOf } from "~/lib/commerce/money-refusal";
import {
  claimRequestKey,
  clearSavedRequest,
  readSavedRequest,
  type SavedRequest,
  type VoidSettlement,
} from "~/lib/commerce/persisted-request-key";
import { fundingProjectTokenConfigSchema } from "~/lib/commerce/investment-preview-contract";
import {
  SPONSOR_AMOUNT_HELP,
  dollarsToPlatformUnits,
  formatSponsorDollars,
  parseSponsorDollars,
  platformUnitsToDollars,
} from "~/lib/commerce/sponsor-amount-contract";
import {
  cancelSavedSponsorship,
  draftSponsorshipRequest,
  settleSponsorshipFailure,
  sponsorshipRequestFlow,
  type RevealedSponsorship,
  type SponsorshipWire,
} from "~/lib/commerce/sponsorship-request";
import { reviewContactHref } from "~/components/azoa/custodial-account-card";
import { evaluateValueActionAccount } from "~/lib/contracts/project-create-contract";
import { cn } from "~/lib/utils";

/** Dollars, because that is what a sponsor is choosing between. */
const QUICK_AMOUNTS = [25, 100, 250, 1000];
const STEP_LABELS = ["Amount", "Review", "Support"];

/** sessionStorage key both this page and /invest/success read the quoted intent under. */
function intentStorageKey(slug: string) {
  return `ardanova:funding-intent:${slug}`;
}

/** The review-step quote a send was made from; null when the bytes sent are a resumed request. */
type SentQuote = {
  quantity: number;
  unitName: string;
  supplySharePercent: number | null;
  dollarAmount: number | null;
} | null;

/** One send in flight: the exact saved request, and the quote it matches (if any). */
type ActiveSend = { request: SavedRequest<SponsorshipWire>; quote: SentQuote };

/** What this page persists for the success page to show as "as quoted", never as confirmed. */
interface QuotedIntent {
  intentId: string;
  /** What the person actually named, in dollars. The figure the receipt leads with. */
  dollarAmount: number | null;
  ardaAmount: number;
  quantity: number;
  unitName: string;
  supplySharePercent: number | null;
}

function formatUsd(value: number) {
  return new Intl.NumberFormat("en-US", {
    style: "currency",
    currency: "USD",
    minimumFractionDigits: 2,
    maximumFractionDigits: 4,
  }).format(value);
}

function formatUnits(value: number, unit: string) {
  return `${new Intl.NumberFormat("en-US").format(value)} ${unit}`;
}

function formatPct(value: number) {
  return `${value.toFixed(4)}%`;
}

const REQUEST_CANCELLED_NOTICE =
  "That earlier request is cancelled. Nothing was taken under it, and nothing ever will be. You can start a new sponsorship.";

const REQUEST_REVEALED_NOTICE =
  "That earlier request may already be moving funds, so it can't be cancelled. It stays saved, and its latest state is shown here.";

const REQUEST_UNCHECKED_NOTICE =
  "We couldn't check that earlier request just now, so it stays saved and nothing new was started. Try again in a moment.";

/** Where a revealed sponsorship stands, in words a sponsor can act on. Never claims it settled unless it did. */
function describeRevealedSponsorship(revealed: RevealedSponsorship): string {
  switch (revealed.status) {
    case "SETTLED":
      return "It went through: the project units are recorded as yours.";
    case "DRAFT":
    case "SETTLEMENT_PENDING":
      return "It is still being completed. Nothing is taken twice.";
    default:
      return revealed.holdingReasonDetail ?? "It is closed.";
  }
}

/** Only ever navigates within this app. A same-origin path is required, never trusted as-is. */
function internalPath(candidate: string, fallback: string): string {
  return candidate.startsWith("/") && !candidate.startsWith("//")
    ? candidate
    : fallback;
}

function StepIndicator({ current }: { current: number }) {
  return (
    <ol
      className="border-border grid grid-cols-3 border"
      aria-label="Sponsorship steps"
    >
      {STEP_LABELS.map((label, index) => {
        const number = index + 1;
        const complete = number < current;
        const active = number === current;

        return (
          <li
            key={label}
            className={cn(
              "border-border flex min-h-12 items-center gap-2 border-r px-3 last:border-r-0",
              active && "bg-primary text-primary-foreground",
              complete && "bg-secondary text-foreground",
            )}
            aria-current={active ? "step" : undefined}
          >
            <span
              className={cn(
                "flex size-6 shrink-0 items-center justify-center border font-mono text-xs font-bold",
                active ? "border-primary-foreground" : "border-current",
              )}
              aria-hidden="true"
            >
              {complete ? <Check className="size-3.5" /> : number}
            </span>
            <span className="hidden text-xs font-bold tracking-wide uppercase sm:inline">
              {label}
            </span>
          </li>
        );
      })}
    </ol>
  );
}

/** The step-2 acknowledgements, shown verbatim for a fresh sponsorship and for "Try again" alike. */
function RequiredAcknowledgements({
  checkLocked,
  checkTrust,
  onCheckLocked,
  onCheckTrust,
}: {
  checkLocked: boolean;
  checkTrust: boolean;
  onCheckLocked: (checked: boolean) => void;
  onCheckTrust: (checked: boolean) => void;
}) {
  return (
    <>
      <p className="text-muted-foreground font-mono text-xs font-bold tracking-widest uppercase">
        Required acknowledgements
      </p>

      <label className="border-border flex cursor-pointer items-start gap-3 border p-4">
        <Checkbox
          checked={checkLocked}
          onCheckedChange={(value) => onCheckLocked(Boolean(value))}
          className="mt-0.5"
        />
        <span>
          <span className="block text-sm font-semibold">
            Holding period &amp; availability
          </span>
          <span className="text-muted-foreground mt-1 block text-xs leading-relaxed">
            I understand my project units settle once the sponsorship clears,
            follow milestone progress, and sit in a brief holding period before
            I can move them.
          </span>
        </span>
      </label>

      <label className="border-border flex cursor-pointer items-start gap-3 border p-4">
        <Checkbox
          checked={checkTrust}
          onCheckedChange={(value) => onCheckTrust(Boolean(value))}
          className="mt-0.5"
        />
        <span>
          <span className="block text-sm font-semibold">
            Conditional sponsor protection
          </span>
          <span className="text-muted-foreground mt-1 block text-xs leading-relaxed">
            I understand any protection payout depends on the project&apos;s
            terms, milestone outcome, and treasury funding — it is not a
            guaranteed full refund.
          </span>
        </span>
      </label>
    </>
  );
}

export default function InvestPage() {
  const params = useParams();
  const searchParams = useSearchParams();
  const router = useRouter();
  const { data: session, status: sessionStatus } = useSession();
  const subjectId = session?.user?.id ?? null;
  const slug = params.slug as string;
  // Dollars. The project page hands this over already in dollars (equity-preview.tsx).
  const initialAmount = searchParams.get("amount") ?? "100";
  const accountSetupHref = `/settings/verification?returnTo=${encodeURIComponent(
    `/projects/${slug}/invest`,
  )}`;

  const [step, setStep] = useState(1);
  const [dollarInput, setDollarInput] = useState(initialAmount);
  const [debouncedInput, setDebouncedInput] = useState(initialAmount);
  const [checkLocked, setCheckLocked] = useState(false);
  const [checkTrust, setCheckTrust] = useState(false);
  const [showName, setShowName] = useState(false);
  // Load-bearing: the key AND the exact bytes it covers, persisted BEFORE a request leaves, so a
  // reload or Retry resends the SAME request and `FundingIntentService` replays the intent it
  // already admitted instead of debiting twice. Rules: ~/lib/commerce/AGENTS.md §Persisted request keys.
  const [savedRequest, setSavedRequest] =
    useState<SavedRequest<SponsorshipWire> | null>(null);
  // The send in flight: state for the step-3 render, a ref for the callbacks that outlive it.
  const [activeSend, setActiveSend] = useState<ActiveSend | null>(null);
  const activeSendRef = useRef<ActiveSend | null>(null);
  // "Try again": the SAVED request being re-acknowledged at step 2 before its exact bytes resend.
  const [resumeRequest, setResumeRequest] =
    useState<SavedRequest<SponsorshipWire> | null>(null);
  // What the void route said about the saved key, and the sentence that goes with it.
  const [revealedSponsorship, setRevealedSponsorship] =
    useState<RevealedSponsorship | null>(null);
  const [keyNotice, setKeyNotice] = useState<string | null>(null);
  const [cancelling, setCancelling] = useState(false);
  // True ONLY when the void route answered `voided` for the key this attempt used: the one fact that
  // lets the page say "closed, nothing was or will be taken". An empty `savedRequest` is not that fact.
  const [released, setReleased] = useState(false);

  const voidSponsorship = api.fundingIntent.voidRequest.useMutation();
  const voidCall = (idempotencyKey: string) =>
    voidSponsorship.mutateAsync({ idempotencyKey });

  /** Puts a void-settled key on screen: released, revealed (kept, with its state), or kept. */
  const showSponsorshipSettlement = (
    settled: VoidSettlement<SponsorshipWire, RevealedSponsorship>,
  ) => {
    if (settled.kind === "released") {
      setSavedRequest(null);
      setRevealedSponsorship(null);
      setReleased(true);
      return;
    }
    setReleased(false);
    setSavedRequest(settled.saved ?? activeSendRef.current?.request ?? null);
    if (settled.kind === "revealed") setRevealedSponsorship(settled.revealed);
  };

  const checkout = api.fundingIntent.createCheckout.useMutation({
    onSuccess: ({ intentId, checkoutUrl }, variables) => {
      // A 200 hands over the server's intent id - SETTLEMENT_PENDING included - so from here the
      // success page decides by that intent's STATE and the key's job (one admission) is done. This
      // is a release by state, not by a code; see ~/lib/commerce/AGENTS.md §Persisted request keys.
      if (subjectId) {
        clearSavedRequest(
          window.localStorage,
          sponsorshipRequestFlow(variables.projectTokenConfigId),
          subjectId,
          variables.idempotencyKey,
        );
      }
      setSavedRequest(null);
      setRevealedSponsorship(null);
      setKeyNotice(null);

      // The success page shows "as quoted" only for a send that matched the review-step quote;
      // a resumed request's bytes predate this screen, so it carries no quote of its own.
      const sent = activeSendRef.current;
      try {
        window.sessionStorage.setItem(
          intentStorageKey(slug),
          JSON.stringify({
            intentId,
            dollarAmount:
              sent?.quote?.dollarAmount ??
              (sent ? sent.request.displayMinorUnits / 100 : null),
            ardaAmount: Number(variables.amount),
            quantity: sent?.quote?.quantity ?? 0,
            unitName: sent?.quote?.unitName ?? "",
            supplySharePercent: sent?.quote?.supplySharePercent ?? null,
          } satisfies QuotedIntent),
        );
      } catch {
        // Best-effort convenience only; the success page still works from the intent id alone.
      }

      router.push(
        internalPath(
          checkoutUrl,
          `/projects/${slug}/invest/success?intent=${encodeURIComponent(intentId)}`,
        ),
      );
    },
    onError: (error, variables) => {
      if (!subjectId) return;
      const flow = sponsorshipRequestFlow(variables.projectTokenConfigId);
      // Kept until the server says otherwise, so "closed" never shows while the void is in flight.
      setSavedRequest(
        readSavedRequest(window.localStorage, flow, subjectId) ??
          activeSendRef.current?.request ??
          null,
      );
      // No code releases the key on its own. A final-looking one (`definite`, `finished`) asks the
      // void route, whose `voided` is the only release; a post-commit 400 with no code keeps it.
      void settleSponsorshipFailure({
        storage: window.localStorage,
        flow,
        subjectId,
        requestKey: variables.idempotencyKey,
        moneyCode: moneyCodeOf(error),
        voidRequest: voidCall,
      }).then(showSponsorshipSettlement);
    },
  });

  useEffect(() => {
    const timer = window.setTimeout(() => setDebouncedInput(dollarInput), 400);
    return () => window.clearTimeout(timer);
  }, [dollarInput]);

  const projectQuery = api.project.getById.useQuery({ id: slug });
  const accountStatus = api.azoaCustodialAccount.getStatus.useQuery(undefined, {
    retry: false,
  });
  // Three-way, never a boolean: an account held for a human decision is not an account with
  // setup left to finish, and an unread account is neither. Which refusal it is decides the
  // words; only "ready" decides the permission.
  const accountEvaluation = evaluateValueActionAccount(accountStatus.data, {
    loadFailed: Boolean(accountStatus.error),
  });
  const valueAccountReady = accountEvaluation.state === "ready";
  const configQuery = api.projectTokens.getConfigByProject.useQuery(
    { projectId: projectQuery.data?.id ?? "" },
    { enabled: Boolean(projectQuery.data?.id) },
  );
  const configResult = fundingProjectTokenConfigSchema.safeParse(
    configQuery.data,
  );
  const config = configResult.success ? configResult.data : undefined;
  const configContractInvalid =
    configQuery.data !== undefined && !configResult.success;

  // Surfaces an unfinished sponsorship from BEFORE a reload (or a closed tab), so the "Retry
  // uses the same idempotency key" promise at step 3 holds even after one, and a changed amount
  // is never silently admitted as a second sponsorship of the same project.
  useEffect(() => {
    if (!config?.id || !subjectId) return;
    setSavedRequest(
      readSavedRequest(
        window.localStorage,
        sponsorshipRequestFlow(config.id),
        subjectId,
      ),
    );
  }, [config?.id, subjectId]);

  // What the person typed, in DOLLARS. The platform-unit figure is derived from it below
  // and never typed - the founder's ask was inverted this way first, and a sponsor
  // spending in a unit they never chose was the other half of the same story.
  const currentDollars = parseSponsorDollars(dollarInput);
  const previewDollars = parseSponsorDollars(debouncedInput);
  const previewMatchesInput =
    currentDollars !== null &&
    previewDollars !== null &&
    currentDollars.normalized === previewDollars.normalized;

  const ardaBalanceQuery = api.tokenBalances.getArdaBalance.useQuery(
    undefined,
    { enabled: valueAccountReady, retry: false },
  );
  const ardaBalanceData = ardaBalanceQuery.data;
  const availableArda =
    ardaBalanceData && "availableBalance" in ardaBalanceData
      ? ardaBalanceData.availableBalance
      : null;

  // One hop: ARDA -> project units. ardaPerUnit mirrors ExchangeService.GetDeclaredRateAsync
  // (unitValue / ardaValue); quantity floors and chargedArda ceils, mirroring
  // FundingIntentService.TryQuote so the preview reads the same way the server will price it.
  const tokenValueQuery = api.exchange.getProjectTokenValue.useQuery(
    { configId: config?.id ?? "" },
    { enabled: Boolean(config?.id) },
  );
  const ardaValueQuery = api.exchange.getArdaValue.useQuery(undefined, {
    enabled: Boolean(config?.id),
  });
  const estimateError = tokenValueQuery.error ?? ardaValueQuery.error;
  const estimateLoading = tokenValueQuery.isLoading || ardaValueQuery.isLoading;

  const usdPerUnit = tokenValueQuery.data;
  const usdPerArda = ardaValueQuery.data;
  const ardaPerUnit =
    usdPerUnit !== undefined && usdPerArda !== undefined && usdPerArda > 0
      ? usdPerUnit / usdPerArda
      : null;
  const priceUnavailable = ardaPerUnit !== null && ardaPerUnit <= 0;

  // Dollars -> platform units -> project units. The middle leg is the wire contract, not
  // a thing a person is asked to hold in their head; the route still settles in ARDA.
  const currentArda =
    currentDollars && dollarsToPlatformUnits(currentDollars.value, usdPerArda);
  const previewArda =
    previewDollars && dollarsToPlatformUnits(previewDollars.value, usdPerArda);

  const insufficientArda =
    availableArda !== null &&
    currentArda !== null &&
    currentArda !== undefined &&
    currentArda > availableArda;
  const availableDollars = platformUnitsToDollars(
    availableArda ?? 0,
    usdPerArda,
  );

  const quantity =
    previewMatchesInput && previewArda && ardaPerUnit && ardaPerUnit > 0
      ? Math.floor(previewArda / ardaPerUnit)
      : null;
  const chargedArda =
    quantity && quantity > 0 && ardaPerUnit
      ? Math.ceil(quantity * ardaPerUnit * 100) / 100
      : null;
  const chargedDollars =
    chargedArda !== null
      ? platformUnitsToDollars(chargedArda, usdPerArda)
      : null;
  const remainderDollars =
    previewDollars && chargedDollars !== null
      ? Math.max(
          0,
          Math.round((previewDollars.value - chargedDollars) * 100) / 100,
        )
      : 0;
  const supplyShare =
    quantity && quantity > 0 && config && config.totalSupply > 0
      ? (quantity / config.totalSupply) * 100
      : null;
  const hasQuote =
    !estimateLoading &&
    !estimateError &&
    !priceUnavailable &&
    quantity !== null &&
    quantity > 0 &&
    chargedArda !== null;

  // "Try again" estimates the SAVED amount at today's rate - what a never-admitted request will cost.
  // An admitted dormant DRAFT keeps the quote locked when it was admitted, so the copy says both.
  const resumeArda = resumeRequest ? Number(resumeRequest.wire.amount) : null;
  const resumeQuantity =
    resumeArda !== null &&
    Number.isFinite(resumeArda) &&
    ardaPerUnit &&
    ardaPerUnit > 0
      ? Math.floor(resumeArda / ardaPerUnit)
      : null;

  // The review step re-reads these at submit time, so the intent stored for the success page
  // reflects what the person actually saw on the review screen.
  const lastQuoteRef = useRef<{
    quantity: number;
    unitName: string;
    supplySharePercent: number | null;
    dollarAmount: number | null;
  } | null>(null);
  useEffect(() => {
    if (hasQuote && quantity && config) {
      lastQuoteRef.current = {
        quantity,
        unitName: config.unitName,
        supplySharePercent: supplyShare,
        dollarAmount: chargedDollars,
      };
    }
  }, [hasQuote, quantity, config, supplyShare, chargedDollars]);

  const handleQuickAmount = useCallback((amount: number) => {
    const next = String(amount);
    setDollarInput(next);
    setDebouncedInput(next);
  }, []);

  // What a FRESH sponsorship of the typed dollars would send at today's rate. Only ever used to
  // mint a key or to recognise the saved request; a saved request is never rebuilt from it.
  const currentDraft =
    config && currentDollars
      ? draftSponsorshipRequest({
          projectTokenConfigId: config.id,
          dollars: currentDollars.value,
          usdPerArda,
          displayNameConsent: showName,
        })
      : null;
  const sessionReady = sessionStatus !== "loading" && subjectId !== null;

  /** Sends EXACTLY the saved bytes under their key. */
  const sendSponsorship = (request: SavedRequest<SponsorshipWire>) => {
    const send: ActiveSend = {
      request,
      quote:
        currentDraft?.amount === request.wire.amount
          ? lastQuoteRef.current
          : null,
    };
    activeSendRef.current = send;
    setActiveSend(send);
    setReleased(false);
    setStep(3);
    checkout.mutate({ ...request.wire, idempotencyKey: request.requestKey });
  };

  const beginCheckout = () => {
    if (
      !config ||
      !currentDraft ||
      !hasQuote ||
      !previewMatchesInput ||
      !currentDollars ||
      !sessionReady ||
      !subjectId
    ) {
      return;
    }

    const claim = claimRequestKey(
      window.localStorage,
      sponsorshipRequestFlow(config.id),
      subjectId,
      currentDraft,
      Math.round(currentDollars.value * 100),
    );
    if (claim.kind === "pending") {
      // Never silently replaced: an unresolved key for a DIFFERENT request must be resumed
      // first, or one lost sponsorship becomes two debits.
      setSavedRequest(claim.pending);
      setStep(1);
      return;
    }

    sendSponsorship(claim.request);
  };

  /**
   * "Try again" (H-1): the SAVED request - its own bytes, never recomputed at today's rate - is
   * re-acknowledged at step 2 before it resends, because a request that was never admitted is
   * priced when it finally is.
   */
  const beginResume = () => {
    if (!config || !sessionReady || !subjectId) return;
    const saved =
      readSavedRequest(
        window.localStorage,
        sponsorshipRequestFlow(config.id),
        subjectId,
      ) ?? savedRequest;
    if (!saved) return;
    setResumeRequest(saved);
    setCheckLocked(false);
    setCheckTrust(false);
    setKeyNotice(null);
    checkout.reset();
    setStep(2);
  };

  const sendResumedSponsorship = () => {
    if (!resumeRequest || !checkLocked || !checkTrust || !sessionReady) return;
    const request = resumeRequest;
    setResumeRequest(null);
    sendSponsorship(request);
  };

  /**
   * "Cancel that request" (H-1): the server voids the saved key - a tombstone if nothing was
   * admitted, a cancel if nothing was sent - or reveals the sponsorship that may move funds.
   */
  const cancelSavedRequest = async () => {
    if (!config || !sessionReady || !subjectId || cancelling) return;
    setCancelling(true);
    setKeyNotice(null);
    try {
      const settled = await cancelSavedSponsorship({
        storage: window.localStorage,
        flow: sponsorshipRequestFlow(config.id),
        subjectId,
        voidRequest: voidCall,
      });
      if (settled.kind === "none" || settled.kind === "released") {
        setSavedRequest(null);
        setRevealedSponsorship(null);
        setResumeRequest(null);
        setReleased(settled.kind === "released");
        if (settled.kind === "released") setKeyNotice(REQUEST_CANCELLED_NOTICE);
        checkout.reset();
        setStep(1);
        return;
      }
      showSponsorshipSettlement(settled);
      setKeyNotice(
        settled.kind === "revealed"
          ? REQUEST_REVEALED_NOTICE
          : REQUEST_UNCHECKED_NOTICE,
      );
    } finally {
      setCancelling(false);
    }
  };

  const handleNext = () => {
    if (step === 1 && hasQuote && previewMatchesInput && !insufficientArda)
      setStep(2);
    if (step === 2 && checkLocked && checkTrust) beginCheckout();
  };

  const handleBack = () => {
    if (step > 1) {
      setResumeRequest(null);
      setStep((current) => current - 1);
      return;
    }
    router.push(`/projects/${slug}`);
  };

  if (projectQuery.isLoading || configQuery.isLoading) {
    return (
      <div className="flex min-h-[60vh] items-center justify-center p-6">
        <div className="flex items-center gap-3" role="status">
          <Loader2 className="text-primary size-5 animate-spin" />
          <span className="font-mono text-sm">Loading funding terms…</span>
        </div>
      </div>
    );
  }

  if (
    projectQuery.error ||
    configQuery.error ||
    !projectQuery.data ||
    !config ||
    configContractInvalid
  ) {
    return (
      <div className="mx-auto flex min-h-[60vh] max-w-xl flex-col items-start justify-center gap-5 p-6">
        <AlertCircle className="text-destructive size-10" aria-hidden="true" />
        <div>
          <h1 className="font-mono text-2xl font-bold">
            Funding terms unavailable
          </h1>
          <p className="text-muted-foreground mt-2 text-sm">
            We couldn&apos;t load valid funding terms for this project right
            now. Refresh or check back shortly.
          </p>
        </div>
        <Button asChild variant="outline">
          <Link href={`/projects/${slug}`}>
            <ArrowLeft className="size-4" />
            Back to project
          </Link>
        </Button>
      </div>
    );
  }

  if (config.gateStatus !== "FUNDING") {
    const roundStatusLabel =
      config.gateStatus === "ACTIVE"
        ? "Active milestone"
        : config.gateStatus === "SUCCEEDED"
          ? "Goal reached"
          : config.gateStatus === "FAILED"
            ? "Goal not met"
            : "Closed";

    return (
      <div className="mx-auto flex min-h-[60vh] max-w-xl flex-col items-start justify-center gap-5 p-6">
        <Lock className="text-muted-foreground size-10" aria-hidden="true" />
        <div>
          <p className="text-muted-foreground font-mono text-xs font-bold tracking-widest uppercase">
            Round status · {roundStatusLabel}
          </p>
          <h1 className="mt-2 font-mono text-2xl font-bold">
            Funding is not open
          </h1>
          <p className="text-muted-foreground mt-2 text-sm">
            This project isn&apos;t accepting new sponsorships right now.
          </p>
        </div>
        <Button asChild variant="outline">
          <Link href={`/projects/${slug}`}>
            <ArrowLeft className="size-4" />
            Back to project
          </Link>
        </Button>
      </div>
    );
  }

  if (!valueAccountReady) {
    const accountUnderReview =
      !accountStatus.isPending && accountEvaluation.state === "under-review";
    const reviewContact = accountUnderReview ? reviewContactHref() : null;
    const accountSetupEyebrow = accountUnderReview
      ? "Account review"
      : "Account setup";
    const accountSetupHeading = accountStatus.isPending
      ? "Checking your account setup"
      : accountUnderReview
        ? "Your account is being reviewed"
        : accountEvaluation.state === "service-unavailable"
          ? "We could not confirm your account setup"
          : "Complete account setup before funding";
    // The held-review sentence is the shared contract's, so it matches the server's refusal
    // word for word; the other two keep this page's own funding wording. The node's
    // `unavailableReason` is a provider diagnostic and is never printed at a sponsor.
    const accountSetupMessage = accountStatus.isPending
      ? "We are checking the account setup required for funding. Support remains unavailable until that check is complete."
      : accountUnderReview
        ? // The shared contract's own words, matching the server's refusal text.
          accountEvaluation.message
        : accountEvaluation.state === "service-unavailable"
          ? "We could not confirm account setup. To protect your funds, support remains unavailable until the status can be confirmed."
          : "Complete account setup before funding a project. You can still review project details and estimates while setup is pending.";

    return (
      <div className="mx-auto flex min-h-[60vh] max-w-xl flex-col items-start justify-center gap-5 p-6">
        <ShieldCheck className="text-primary size-10" aria-hidden="true" />
        <div>
          <p className="text-primary font-mono text-xs font-bold tracking-widest uppercase">
            {accountSetupEyebrow}
          </p>
          <h1 className="mt-2 font-mono text-2xl font-bold">
            {accountSetupHeading}
          </h1>
          <p className="text-muted-foreground mt-2 text-sm leading-relaxed">
            {accountSetupMessage}
          </p>
        </div>
        <div className="flex flex-wrap gap-3">
          {accountUnderReview ? (
            reviewContact && (
              <Button asChild>
                <a href={reviewContact}>Contact the review team</a>
              </Button>
            )
          ) : (
            <Button asChild>
              <Link href={accountSetupHref}>Review account setup</Link>
            </Button>
          )}
          <Button asChild variant="outline">
            <Link href={`/projects/${slug}`}>
              <ArrowLeft className="size-4" />
              Back to project
            </Link>
          </Button>
        </div>
      </div>
    );
  }

  const projectTitle = projectQuery.data.title ?? "this project";

  return (
    <div className="mx-auto w-full max-w-3xl px-4 py-6 sm:px-6 sm:py-10">
      <Button
        type="button"
        variant="ghost"
        onClick={handleBack}
        className="mb-6 -ml-3"
        disabled={step === 3 && checkout.isPending}
      >
        <ArrowLeft className="size-4" />
        {step === 1 ? "Back to project" : "Back"}
      </Button>

      <header className="border-foreground border-y py-6 sm:py-8">
        <p className="text-primary font-mono text-xs font-bold tracking-[0.2em] uppercase">
          Project funding
        </p>
        <h1 className="mt-3 text-3xl font-black tracking-tight sm:text-5xl">
          Fund {projectTitle}
        </h1>
        <p className="text-muted-foreground mt-3 max-w-2xl text-sm sm:text-base">
          Choose an amount, review your estimated project units, and sponsor
          directly from your balance.
        </p>
      </header>

      <div className="my-6">
        <StepIndicator current={step} />
      </div>

      {keyNotice && (
        <p
          role="status"
          className="border-border bg-muted/30 mb-5 border-2 p-4 text-sm"
        >
          {keyNotice}
        </p>
      )}

      {savedRequest && step < 3 && !resumeRequest && (
        <section
          role="status"
          className="border-foreground bg-secondary mb-5 flex flex-col gap-3 border-2 p-5"
        >
          <div className="flex items-start gap-3">
            <Clock className="mt-0.5 h-5 w-5 shrink-0" />
            <div>
              <h2 className="font-mono text-sm font-black uppercase">
                Resume unfinished sponsorship
              </h2>
              <p className="text-muted-foreground mt-1 text-sm">
                You started a{" "}
                {formatSponsorDollars(savedRequest.displayMinorUnits / 100)}{" "}
                sponsorship that didn&apos;t finish confirming. Retry to check
                or complete that same request without a duplicate charge, or
                cancel it if no funds moved.
              </p>
              {revealedSponsorship && (
                <p className="mt-2 text-sm">
                  {describeRevealedSponsorship(revealedSponsorship)}{" "}
                  <Link
                    className="underline"
                    href={`/projects/${slug}/invest/success?intent=${encodeURIComponent(revealedSponsorship.intentId)}`}
                  >
                    See that sponsorship
                  </Link>
                </p>
              )}
            </div>
          </div>
          <div className="flex flex-wrap gap-3 sm:justify-end">
            <Button
              type="button"
              variant="outline"
              disabled={!sessionReady || checkout.isPending || cancelling}
              onClick={() => void cancelSavedRequest()}
            >
              {cancelling ? "Checking…" : "Cancel that request"}
            </Button>
            <Button
              type="button"
              disabled={!sessionReady || checkout.isPending || cancelling}
              onClick={beginResume}
            >
              Try again
            </Button>
          </div>
        </section>
      )}

      {step === 1 && (
        <section className="space-y-5" aria-labelledby="amount-heading">
          <Card className="border-foreground">
            <CardContent className="space-y-5 p-5 sm:p-6">
              <div>
                <p className="text-muted-foreground font-mono text-xs font-bold tracking-widest uppercase">
                  01 · Define an amount
                </p>
                <h2 id="amount-heading" className="mt-2 text-2xl font-bold">
                  How much would you like to put in?
                </h2>
              </div>

              <div className="flex flex-wrap gap-2" aria-label="Quick amounts">
                {QUICK_AMOUNTS.map((amount) => (
                  <button
                    key={amount}
                    type="button"
                    onClick={() => handleQuickAmount(amount)}
                    aria-pressed={dollarInput === String(amount)}
                    className={cn(
                      "min-h-11 border px-4 font-mono text-sm font-bold transition-colors",
                      dollarInput === String(amount)
                        ? "border-primary bg-primary text-primary-foreground"
                        : "border-border bg-background text-foreground hover:border-foreground",
                    )}
                  >
                    {formatSponsorDollars(amount)}
                  </button>
                ))}
              </div>

              <div>
                <label
                  htmlFor="funding-amount"
                  className="mb-2 block text-sm font-semibold"
                >
                  Another amount
                </label>
                <div className="relative">
                  {/* The affix is a dollar sign, on the LEFT, where money is written. The
                      ticker chip that used to sit on the right is the same shape the
                      founder's ask lost when it became a dollar field. */}
                  <span
                    className="text-muted-foreground absolute top-1/2 left-4 -translate-y-1/2 font-mono text-lg"
                    aria-hidden="true"
                  >
                    $
                  </span>
                  <Input
                    id="funding-amount"
                    type="number"
                    inputMode="decimal"
                    value={dollarInput}
                    onChange={(event) => setDollarInput(event.target.value)}
                    className="border-foreground h-12 pl-9 font-mono text-lg"
                    placeholder="0.00"
                    min="1"
                    step="0.01"
                    aria-invalid={currentDollars === null}
                    aria-describedby="funding-amount-help"
                  />
                </div>
                <p
                  id="funding-amount-help"
                  className={cn(
                    "mt-2 text-xs",
                    currentDollars
                      ? "text-muted-foreground"
                      : "text-destructive",
                  )}
                >
                  {SPONSOR_AMOUNT_HELP}
                </p>
              </div>

              {availableDollars !== null && (
                <p className="text-muted-foreground text-xs">
                  You have {formatSponsorDollars(availableDollars)} available.
                </p>
              )}

              {insufficientArda &&
                currentDollars &&
                availableDollars !== null && (
                  <div
                    className="border-destructive bg-destructive/5 flex items-start justify-between gap-4 border p-3"
                    role="alert"
                  >
                    <p className="text-destructive text-sm">
                      You have {formatSponsorDollars(availableDollars)}{" "}
                      available, but this needs{" "}
                      {formatSponsorDollars(currentDollars.value)}.
                    </p>
                    <Button
                      asChild
                      size="sm"
                      variant="outline"
                      className="shrink-0"
                    >
                      <Link href="/portfolio/add-funds">
                        <Plus className="size-4" />
                        Add funds
                      </Link>
                    </Button>
                  </div>
                )}
            </CardContent>
          </Card>

          <Card className="border-primary bg-primary/5">
            <CardContent className="space-y-4 p-5 sm:p-6">
              <div>
                <p className="text-primary font-mono text-xs font-bold tracking-widest uppercase">
                  Your share of this project
                </p>
                <h2 className="mt-2 text-xl font-bold">
                  What this could get you
                </h2>
              </div>

              {!currentDollars ? (
                <p className="text-muted-foreground text-sm">
                  Enter a valid amount to request an estimate.
                </p>
              ) : !previewMatchesInput || estimateLoading ? (
                <div
                  className="text-muted-foreground flex items-center gap-2 text-sm"
                  role="status"
                >
                  <Loader2 className="size-4 animate-spin" />
                  Updating the estimate…
                </div>
              ) : estimateError ? (
                <div className="border-destructive border p-3" role="alert">
                  <p className="text-destructive text-sm font-semibold">
                    Estimate unavailable
                  </p>
                  <p className="text-muted-foreground mt-1 text-xs">
                    Couldn&apos;t calculate unit pricing right now. Try again in
                    a moment.
                  </p>
                </div>
              ) : priceUnavailable ? (
                <p className="text-muted-foreground text-sm">
                  This project has no price yet, so nothing was taken.
                </p>
              ) : hasQuote && quantity && chargedArda !== null ? (
                <div className="space-y-4">
                  <ConversionChain
                    dollarAmount={chargedDollars ?? 0}
                    ardaAmount={chargedArda}
                    projectUnits={quantity}
                    unitName={config.unitName}
                  />

                  <p className="text-sm">
                    You&apos;ll hold{" "}
                    <strong>{formatUnits(quantity, config.unitName)}</strong>
                  </p>

                  <details className="border-border border p-3 text-sm">
                    <summary className="cursor-pointer font-semibold">
                      Show my share of the project
                    </summary>
                    <p className="text-muted-foreground mt-2 text-xs leading-relaxed">
                      {supplyShare === null
                        ? "Share percentage is not available."
                        : `${formatPct(supplyShare)} of this project's configured supply.`}{" "}
                      This is not equity, governance power, a redemption right,
                      or a guaranteed USD value.
                    </p>
                  </details>

                  {remainderDollars > 0 && (
                    <p className="text-muted-foreground text-xs">
                      Whole units only —{" "}
                      {formatSponsorDollars(remainderDollars)} above the cost of{" "}
                      {formatUnits(quantity, config.unitName)} stays in your
                      balance.
                    </p>
                  )}
                  {usdPerUnit !== undefined && (
                    <p className="text-muted-foreground text-xs">
                      Reference value: {formatUsd(quantity * usdPerUnit)}
                    </p>
                  )}
                </div>
              ) : (
                <p className="text-muted-foreground text-sm">
                  Increase your amount slightly to cover at least 1{" "}
                  {config.unitName} unit.
                </p>
              )}

              <div className="border-primary text-muted-foreground border-l-4 pl-4 text-xs leading-relaxed">
                <p>
                  Estimate only — nothing is charged until you confirm on the
                  next step, and rates may update before settlement.
                </p>
              </div>
            </CardContent>
          </Card>

          <Button
            type="button"
            className="h-12 w-full font-mono font-bold tracking-wide uppercase"
            disabled={!hasQuote || !previewMatchesInput || insufficientArda}
            onClick={handleNext}
          >
            Continue to review
            <ArrowRight className="size-4" />
          </Button>
        </section>
      )}

      {step === 2 && resumeRequest && (
        <section className="space-y-5" aria-labelledby="resume-heading">
          <Card className="border-foreground">
            <CardContent className="space-y-4 p-5 sm:p-6">
              <div>
                <p className="text-muted-foreground font-mono text-xs font-bold tracking-widest uppercase">
                  02 · Resume sponsorship
                </p>
                <h2 id="resume-heading" className="mt-2 text-2xl font-bold">
                  Confirm your pending request
                </h2>
              </div>
              <p className="text-sm leading-relaxed">
                This safely resends your{" "}
                {formatSponsorDollars(resumeRequest.displayMinorUnits / 100)}{" "}
                sponsorship. If it already cleared, you&apos;ll see the result
                with no duplicate charge. If it already entered settlement, it
                completes at its locked quote; otherwise it uses today&apos;s
                rate
                {resumeQuantity !== null && resumeQuantity > 0
                  ? `: about ${formatUnits(resumeQuantity, config.unitName)}`
                  : ""}
                .
              </p>
              <p className="text-muted-foreground text-xs">
                {resumeRequest.wire.displayNameConsent
                  ? "Your name is shown to other backers, as you chose before."
                  : "Your name is not shown to other backers, as you chose before."}
              </p>
            </CardContent>
          </Card>

          <Card className="border-foreground">
            <CardContent className="space-y-5 p-5 sm:p-6">
              <RequiredAcknowledgements
                checkLocked={checkLocked}
                checkTrust={checkTrust}
                onCheckLocked={setCheckLocked}
                onCheckTrust={setCheckTrust}
              />
            </CardContent>
          </Card>

          <Button
            type="button"
            className="h-12 w-full font-mono font-bold tracking-wide uppercase"
            disabled={
              !checkLocked || !checkTrust || checkout.isPending || !sessionReady
            }
            onClick={sendResumedSponsorship}
          >
            {sessionReady ? "Send it again" : "Checking your session…"}
            <ArrowRight className="size-4" />
          </Button>
        </section>
      )}

      {step === 2 &&
        !resumeRequest &&
        hasQuote &&
        currentDollars &&
        quantity &&
        chargedArda !== null && (
          <section className="space-y-5" aria-labelledby="review-heading">
            <Card className="border-foreground">
              <CardContent className="space-y-4 p-5 sm:p-6">
                <div>
                  <p className="text-muted-foreground font-mono text-xs font-bold tracking-widest uppercase">
                    02 · Review sponsorship
                  </p>
                  <h2 id="review-heading" className="mt-2 text-2xl font-bold">
                    Sponsorship summary
                  </h2>
                </div>

                <ConversionChain
                  dollarAmount={chargedDollars ?? 0}
                  ardaAmount={chargedArda}
                  projectUnits={quantity}
                  unitName={config.unitName}
                />

                <details className="border-border border p-3 text-sm">
                  <summary className="cursor-pointer font-semibold">
                    Show my share of the project
                  </summary>
                  <p className="text-muted-foreground mt-2 text-xs leading-relaxed">
                    {supplyShare === null
                      ? "Share percentage is not available."
                      : `${formatPct(supplyShare)} of this project's configured supply.`}{" "}
                    This is not equity, governance power, or a redemption right.
                  </p>
                </details>

                <p className="text-muted-foreground text-xs leading-relaxed">
                  Confirming moves the funds above from your balance and records
                  your sponsorship. You&apos;ll track final confirmation on the
                  next screen.
                </p>
              </CardContent>
            </Card>

            <Card className="border-foreground">
              <CardContent className="space-y-5 p-5 sm:p-6">
                <RequiredAcknowledgements
                  checkLocked={checkLocked}
                  checkTrust={checkTrust}
                  onCheckLocked={setCheckLocked}
                  onCheckTrust={setCheckTrust}
                />

                <label className="border-border flex cursor-pointer items-start gap-3 border p-4">
                  <Checkbox
                    checked={showName}
                    onCheckedChange={(value) => setShowName(Boolean(value))}
                    className="mt-0.5"
                  />
                  <span>
                    <span className="block text-sm font-semibold">
                      Show my name to other backers
                    </span>
                    <span className="text-muted-foreground mt-1 block text-xs leading-relaxed">
                      Optional, and off by default — your support is counted
                      either way. Leave it off and your pledge is only ever
                      counted in the total.
                    </span>
                  </span>
                </label>
              </CardContent>
            </Card>

            <Button
              type="button"
              className="h-12 w-full font-mono font-bold tracking-wide uppercase"
              // Until the session resolves there is no subject to save a key under, and a press
              // that silently does nothing reads as a broken button.
              disabled={
                !checkLocked ||
                !checkTrust ||
                checkout.isPending ||
                !sessionReady
              }
              onClick={handleNext}
            >
              {sessionReady ? "Support this project" : "Checking your session…"}
              <ArrowRight className="size-4" />
            </Button>
          </section>
        )}

      {step === 3 && (
        <section aria-labelledby="checkout-heading">
          <Card
            className={cn(
              "border-foreground",
              checkout.error && "border-destructive",
            )}
          >
            <CardContent className="flex flex-col items-start gap-5 p-6 sm:p-8">
              {checkout.isPending ? (
                <Loader2
                  className="text-primary size-10 animate-spin"
                  aria-hidden="true"
                />
              ) : checkout.error ? (
                <AlertCircle
                  className="text-destructive size-10"
                  aria-hidden="true"
                />
              ) : (
                <ShieldCheck
                  className="text-primary size-10"
                  aria-hidden="true"
                />
              )}

              <div>
                <p className="text-muted-foreground font-mono text-xs font-bold tracking-widest uppercase">
                  03 · Confirming your sponsorship
                </p>
                <h2 id="checkout-heading" className="mt-2 text-2xl font-bold">
                  {checkout.isPending
                    ? "Moving your funds now"
                    : checkout.error
                      ? "Sponsorship didn't complete"
                      : "Redirecting…"}
                </h2>
                <p className="text-muted-foreground mt-2 text-sm leading-relaxed">
                  {checkout.isPending
                    ? "Moving your funds and recording your project units now — confirmation will appear shortly."
                    : checkout.error
                      ? describeFundingError(checkout.error)
                      : "Your sponsorship was accepted. Taking you to its status now."}
                </p>
              </div>

              <div className="border-border w-full border-y py-3 text-sm">
                <div className="flex justify-between gap-4">
                  <span className="text-muted-foreground">Amount spent</span>
                  <span className="font-mono font-bold">
                    {activeSend?.quote?.dollarAmount != null
                      ? formatSponsorDollars(activeSend.quote.dollarAmount)
                      : activeSend
                        ? formatSponsorDollars(
                            activeSend.request.displayMinorUnits / 100,
                          )
                        : "Unavailable"}
                  </span>
                </div>
              </div>

              {checkout.error && savedRequest && (
                <div className="w-full space-y-3">
                  {revealedSponsorship && (
                    <p className="text-sm">
                      {describeRevealedSponsorship(revealedSponsorship)}{" "}
                      <Link
                        className="underline"
                        href={`/projects/${slug}/invest/success?intent=${encodeURIComponent(revealedSponsorship.intentId)}`}
                      >
                        See that sponsorship
                      </Link>
                    </p>
                  )}
                  {keyNotice && <p className="text-sm">{keyNotice}</p>}
                  <p className="text-muted-foreground text-xs leading-relaxed">
                    Retrying safely checks or completes this exact sponsorship
                    without creating a duplicate charge. Cancelling closes the
                    request only if no funds moved.
                  </p>
                  <div className="grid gap-3 sm:grid-cols-2">
                    <Button
                      type="button"
                      variant="outline"
                      onClick={() => void cancelSavedRequest()}
                      disabled={
                        !sessionReady || cancelling || voidSponsorship.isPending
                      }
                    >
                      {cancelling ? "Checking…" : "Cancel that request"}
                    </Button>
                    <Button
                      type="button"
                      onClick={beginResume}
                      disabled={
                        !sessionReady || cancelling || voidSponsorship.isPending
                      }
                    >
                      Try again
                    </Button>
                  </div>
                </div>
              )}

              {checkout.error && !savedRequest && (
                <div className="w-full space-y-3">
                  <p className="text-muted-foreground text-xs leading-relaxed">
                    {released
                      ? "Request cancelled — nothing was taken from your balance. You can start a new sponsorship."
                      : "We couldn't confirm whether that request went through. Reload this page to check status before starting a new one."}
                  </p>
                  <Button
                    type="button"
                    variant="outline"
                    onClick={() => setStep(1)}
                    className="w-full"
                  >
                    Change the amount
                  </Button>
                </div>
              )}

              <div className="border-border text-muted-foreground flex items-start gap-2 border p-3 text-xs">
                <ShieldCheck
                  className="text-primary mt-0.5 size-4 shrink-0"
                  aria-hidden="true"
                />
                Final confirmation always comes from your official sponsorship
                record in your portfolio.
              </div>
            </CardContent>
          </Card>
        </section>
      )}
    </div>
  );
}
