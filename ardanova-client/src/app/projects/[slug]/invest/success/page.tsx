"use client";

import { formatSponsorDollars } from "~/lib/commerce/sponsor-amount-contract";
import { Suspense, useEffect, useMemo, useRef, useState } from "react";
import { useParams, useSearchParams } from "next/navigation";
import Link from "next/link";
import { api } from "~/trpc/react";
import { Button } from "~/components/ui/button";
import { Card, CardContent } from "~/components/ui/card";
import {
  AlertCircle,
  ArrowLeft,
  Briefcase,
  CheckCircle2,
  Clock3,
  Lock,
} from "lucide-react";
import {
  describeFundingError,
  getFundingIntentPresentation,
} from "~/lib/commerce/funding-intent-status";

/** How long this page keeps asking the server before it stops polling and just says "we'll email you". */
const POLL_TIMEOUT_MS = 3 * 60 * 1000;
const POLL_INTERVAL_MS = 5000;

/** What the invest page persisted at checkout time — an estimate, never the confirmed figure. */
interface QuotedIntent {
  intentId: string;
  /**
   * Dollars, the unit the sponsor typed. Null for an intent quoted before the sponsor surface
   * was inverted; the receipt then falls back to the settlement figure rather than inventing one.
   */
  dollarAmount?: number | null;
  ardaAmount: number;
  quantity: number;
  unitName: string;
  supplySharePercent: number | null;
}

function readQuotedIntent(slug: string): QuotedIntent | null {
  try {
    const raw = window.sessionStorage.getItem(
      `ardanova:funding-intent:${slug}`,
    );
    if (!raw) return null;
    const parsed: unknown = JSON.parse(raw);
    if (
      parsed &&
      typeof parsed === "object" &&
      "intentId" in parsed &&
      typeof (parsed as { intentId: unknown }).intentId === "string"
    ) {
      return parsed as QuotedIntent;
    }
    return null;
  } catch {
    return null;
  }
}

/**
 * The server's own date and sentence, read off the status payload.
 *
 * `FundingIntentStatusDto` returns both (`ReleaseNotBefore`, `HoldingReasonDetail`, camel-cased
 * by the API's serializer) and the `FundingIntentStatus` interface in
 * `~/lib/api/ardanova/endpoints/funding-intents.ts` now declares them, so this helper is a
 * narrowing step rather than a workaround: it turns an empty string into null so the copy
 * below never renders a blank date or a blank reason as if the server had said something.
 */
function readServerFacts(intent: unknown): {
  releaseNotBefore: string | null;
  holdingReasonDetail: string | null;
} {
  if (!intent || typeof intent !== "object") {
    return { releaseNotBefore: null, holdingReasonDetail: null };
  }
  const record = intent as Record<string, unknown>;
  const release = record.releaseNotBefore;
  const reason = record.holdingReasonDetail;
  return {
    releaseNotBefore: typeof release === "string" && release ? release : null,
    holdingReasonDetail: typeof reason === "string" && reason ? reason : null,
  };
}

/** The release date as a person reads it — "14 March 2026", never a timestamp. */
function formatReleaseDate(iso: string): string | null {
  const parsed = new Date(iso);
  if (Number.isNaN(parsed.getTime())) return null;
  return new Intl.DateTimeFormat("en-GB", {
    day: "numeric",
    month: "long",
    year: "numeric",
  }).format(parsed);
}

function formatPct(value: number) {
  return `${value.toFixed(4)}%`;
}

function formatArda(value: number) {
  return `${new Intl.NumberFormat("en-US", { maximumFractionDigits: 2 }).format(value)} ARDA`;
}

/**
 * What the receipt LEADS with: the dollars the person named. The settlement figure stays
 * underneath, because a receipt that never names it would not reconcile against the ledger.
 */
function describeQuotedSpend(quoted: QuotedIntent): string {
  return quoted.dollarAmount != null
    ? formatSponsorDollars(quoted.dollarAmount)
    : formatArda(quoted.ardaAmount);
}

export default function InvestSuccessPage() {
  return (
    <Suspense
      fallback={
        <div className="bg-background flex min-h-screen items-center justify-center p-4">
          <Clock3 className="text-muted-foreground size-8 animate-pulse" />
        </div>
      }
    >
      <InvestSuccessFlow />
    </Suspense>
  );
}

function InvestSuccessFlow() {
  const params = useParams();
  const searchParams = useSearchParams();
  const slug = params.slug as string;

  const [quotedIntent, setQuotedIntent] = useState<QuotedIntent | null>(null);
  const [timedOut, setTimedOut] = useState(false);
  const pollStartedAtRef = useRef(Date.now());

  useEffect(() => {
    setQuotedIntent(readQuotedIntent(slug));
  }, [slug]);

  const intentId = searchParams.get("intent") ?? quotedIntent?.intentId ?? "";

  useEffect(() => {
    pollStartedAtRef.current = Date.now();
    setTimedOut(false);
  }, [intentId]);

  const {
    data: intent,
    error,
    isLoading,
  } = api.fundingIntent.getStatus.useQuery(
    { intentId },
    {
      enabled: Boolean(intentId),
      refetchInterval: (query) => {
        if (timedOut) return false;
        const nextPresentation = getFundingIntentPresentation({
          status: query.state.data?.status,
        });
        if (!nextPresentation.poll) return false;
        if (Date.now() - pollStartedAtRef.current >= POLL_TIMEOUT_MS) {
          return false;
        }
        return POLL_INTERVAL_MS;
      },
    },
  );

  const serverFacts = useMemo(() => readServerFacts(intent), [intent]);

  const presentation = useMemo(() => {
    if (error) return getFundingIntentPresentation();
    if (Boolean(intentId) && isLoading && !intent) {
      return {
        outcome: "waiting" as const,
        heading: "Confirming sponsorship",
        detail:
          "Checking your sponsorship status now. This page updates automatically.",
        poll: true,
      };
    }
    // The server's own release time and its own refusal sentence. The fixed 30-day window in
    // `funding-intent-status.ts` is now only reachable when the server sends no date at all.
    return getFundingIntentPresentation({
      status: intent?.status,
      reasonDetail: serverFacts.holdingReasonDetail,
      releaseNotBefore: serverFacts.releaseNotBefore,
    });
  }, [error, intent, intentId, isLoading, serverFacts]);

  useEffect(() => {
    if (!intentId || error || !presentation.poll || timedOut) return;
    const elapsed = Date.now() - pollStartedAtRef.current;
    const remaining = Math.max(0, POLL_TIMEOUT_MS - elapsed);
    const timer = window.setTimeout(() => {
      setTimedOut(true);
    }, remaining);
    return () => window.clearTimeout(timer);
  }, [intentId, error, presentation.poll, timedOut]);

  const releaseDate =
    presentation.outcome === "confirmed" && serverFacts.releaseNotBefore
      ? formatReleaseDate(serverFacts.releaseNotBefore)
      : null;

  const progressSteps =
    presentation.outcome === "confirmed"
      ? [
          "Funds transferred and your project units are recorded.",
          releaseDate
            ? `Holding period — your units become movable on ${releaseDate}.`
            : "Holding period — new units sit in a brief hold before moving.",
          "Track available units, distributions, and milestones in your portfolio.",
        ]
      : presentation.outcome === "went-wrong"
        ? [
            "This sponsorship did not complete, and no new units were issued.",
            "Return to the project to review terms or start a fresh sponsorship.",
            "Check your balance and recent activity in your portfolio.",
          ]
        : [
            "Transferring funds from your balance and recording your project units.",
            releaseDate
              ? `Once settled, your units sit in a hold until ${releaseDate}.`
              : "Once settled, new units sit in a brief hold before becoming movable.",
            "Your portfolio updates automatically as soon as settlement finishes.",
          ];

  return (
    <div className="bg-background flex min-h-screen items-center justify-center p-4">
      <div className="w-full max-w-md space-y-6">
        <StatusHero
          presentation={presentation}
          errorMessage={error ? describeFundingError(error) : null}
        />

        {releaseDate && (
          <p className="text-muted-foreground text-center text-xs">
            Movable from{" "}
            <strong className="text-foreground">{releaseDate}</strong> —
            confirmed on your sponsorship record.
          </p>
        )}

        {timedOut && presentation.outcome === "waiting" && (
          <p className="text-muted-foreground text-center text-xs">
            Still processing — you can close this page safely. We&apos;ll email
            you when it finishes, or check your portfolio shortly.
          </p>
        )}

        {quotedIntent &&
          quotedIntent.intentId === intentId &&
          quotedIntent.quantity > 0 && (
            <Card className="border-border bg-muted/20 border-2">
              <CardContent className="space-y-2 p-5">
                <p className="text-muted-foreground font-mono text-[10px] font-bold tracking-widest uppercase">
                  Sponsorship summary
                </p>
                <p className="text-sm">
                  {describeQuotedSpend(quotedIntent)} for{" "}
                  <strong>
                    {quotedIntent.quantity.toLocaleString()}{" "}
                    {quotedIntent.unitName}
                  </strong>
                </p>
                {quotedIntent.dollarAmount != null && (
                  <p className="text-muted-foreground font-mono text-[10px]">
                    Settles as {formatArda(quotedIntent.ardaAmount)} from your
                    balance.
                  </p>
                )}
                {quotedIntent.supplySharePercent !== null && (
                  <details className="text-muted-foreground text-xs">
                    <summary className="text-foreground cursor-pointer font-semibold">
                      Show my share of the project
                    </summary>
                    <p className="mt-1 leading-relaxed">
                      {formatPct(quotedIntent.supplySharePercent)} of this
                      project&apos;s configured supply — not equity, governance
                      power, or a redemption right.
                    </p>
                  </details>
                )}
                <p className="text-muted-foreground text-xs">
                  Submitted quote. Once settlement completes, your confirmed
                  units and official record appear in your portfolio.
                </p>
              </CardContent>
            </Card>
          )}

        <Card className="border-system bg-system/5 border-2">
          <CardContent className="space-y-3 p-5">
            <span className="text-muted-foreground block font-mono text-xs font-bold tracking-widest">
              SPONSORSHIP PROGRESS
            </span>
            <ol className="text-muted-foreground list-none space-y-2 text-sm">
              {progressSteps.map((text, index) => (
                <li key={index} className="flex items-start gap-2">
                  <span className="text-system mt-0.5 font-mono text-xs font-bold">
                    0{index + 1}
                  </span>
                  {text}
                </li>
              ))}
            </ol>

            <div className="text-muted-foreground border-border/40 mt-1 flex items-start gap-2 border p-2 text-xs">
              <Lock className="text-muted-foreground mt-0.5 size-3 shrink-0" />
              <span>
                Only settled sponsorships appear as confirmed holdings in your
                portfolio.
              </span>
            </div>
          </CardContent>
        </Card>

        <div className="flex flex-col gap-3">
          <Button
            asChild
            variant="default"
            className="h-12 w-full font-mono font-bold"
          >
            <Link href="/portfolio">
              <Briefcase className="mr-2 size-4" />
              VIEW MY PORTFOLIO
            </Link>
          </Button>

          <Button asChild variant="outline" className="h-12 w-full font-mono">
            <Link href={`/projects/${slug}`}>
              <ArrowLeft className="mr-2 size-4" />
              BACK TO PROJECT
            </Link>
          </Button>
        </div>
      </div>
    </div>
  );
}

function StatusHero({
  presentation,
  errorMessage,
}: {
  presentation: ReturnType<typeof getFundingIntentPresentation>;
  errorMessage: string | null;
}) {
  const icon =
    presentation.outcome === "confirmed" ? (
      <CheckCircle2 className="text-primary size-10" />
    ) : presentation.outcome === "went-wrong" ? (
      <AlertCircle className="text-destructive size-10" />
    ) : (
      <Clock3 className="text-system size-10" />
    );

  const iconWrapClass =
    presentation.outcome === "went-wrong"
      ? "border-destructive bg-destructive/10"
      : "border-system bg-system/10";

  return (
    <div className="space-y-3 text-center">
      <div
        className={`mx-auto flex size-20 items-center justify-center border-2 ${iconWrapClass}`}
      >
        {icon}
      </div>
      <h1 className="text-foreground font-mono text-2xl font-bold tracking-wide">
        {presentation.heading}
      </h1>
      <p className="text-muted-foreground text-sm">
        {errorMessage ?? presentation.detail}
      </p>
    </div>
  );
}
