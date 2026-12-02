"use client";

import { useEffect, useState, type ReactNode } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useSession } from "next-auth/react";
import {
  ArrowUpRight,
  Banknote,
  Briefcase,
  CircleDollarSign,
  Coins,
  Layers3,
  Loader2,
  Lock,
  PauseCircle,
  Plus,
} from "lucide-react";
import type { PayoutStatus } from "~/lib/api/ardanova/endpoints/payouts";
import { buildSignInHref } from "~/lib/auth-navigation";
import {
  payoutStageLabel,
  summarizePayoutRecords,
} from "~/lib/commerce/portfolio-contract";
import { CommercialCenter } from "~/components/portfolio/commercial-center";
import { api } from "~/trpc/react";
import { Holdings } from "~/components/portfolio/holdings";
import { PLATFORM_UNIT_MISSING_MESSAGE } from "~/lib/platform-unit";
import { Badge } from "~/components/ui/badge";
import { Button } from "~/components/ui/button";
import { Card, CardContent } from "~/components/ui/card";

function formatUsd(value: number): string {
  return new Intl.NumberFormat("en-US", {
    style: "currency",
    currency: "USD",
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(value);
}

function formatInteger(value: number): string {
  return new Intl.NumberFormat("en-US", { maximumFractionDigits: 0 }).format(
    value,
  );
}

function formatDate(value: string): string {
  return new Intl.DateTimeFormat("en-US", {
    month: "short",
    day: "numeric",
    year: "numeric",
  }).format(new Date(value));
}

const statusBadgeVariant = {
  PENDING: "warning",
  PROCESSING: "neon",
  COMPLETED: "outline",
  FAILED: "destructive",
  CANCELLED: "outline",
} as const satisfies Record<
  PayoutStatus,
  "neon" | "warning" | "outline" | "destructive"
>;

export default function PortfolioPage() {
  const { data: session, status: sessionStatus } = useSession();
  const router = useRouter();
  const queryEnabled = Boolean(session?.user?.id);

  const {
    data: portfolio,
    isLoading: portfolioLoading,
    error: portfolioError,
  } = api.tokenBalances.getPortfolio.useQuery(undefined, {
    enabled: queryEnabled,
  });
  const {
    data: ardaBalance,
    isLoading: ardaLoading,
    isFetching: ardaFetching,
    error: ardaError,
    refetch: refetchArdaBalance,
  } = api.tokenBalances.getArdaBalance.useQuery(undefined, {
    enabled: queryEnabled,
    retry: false,
  });
  const platformUnitMissing =
    ardaError?.message === PLATFORM_UNIT_MISSING_MESSAGE;
  const [balanceRetried, setBalanceRetried] = useState(false);
  const {
    data: payouts,
    isLoading: payoutsLoading,
    error: payoutsError,
  } = api.payouts.getPayoutsByUser.useQuery(undefined, {
    enabled: queryEnabled,
  });

  useEffect(() => {
    if (sessionStatus === "unauthenticated") {
      router.replace(buildSignInHref("/portfolio"));
    }
  }, [router, sessionStatus]);

  if (sessionStatus === "loading") {
    return (
      <div className="flex min-h-screen items-center justify-center">
        <Loader2 className="text-primary h-8 w-8 animate-spin" />
      </div>
    );
  }

  if (!session) return null;

  const holdings = portfolio?.holdings ?? [];
  const payoutSummary = summarizePayoutRecords(payouts ?? []);

  function viewPayoutStatus(projectTokenConfigId: string) {
    router.push(
      `/portfolio/withdraw?configId=${encodeURIComponent(projectTokenConfigId)}`,
    );
  }

  return (
    <div className="bg-background min-h-screen">
      <div className="mx-auto max-w-5xl space-y-8 px-4 py-8">
        <header className="border-foreground grid gap-5 border-b-2 pb-6 md:grid-cols-[1fr_auto] md:items-end">
          <div className="min-w-0">
            <p className="text-primary font-mono text-xs tracking-[0.22em] uppercase">
              Recorded positions
            </p>
            <h1 className="text-foreground mt-2 flex items-center gap-3 text-4xl font-black tracking-tight uppercase">
              <Briefcase className="h-8 w-8" />
              Portfolio
            </h1>
            <p className="text-muted-foreground mt-3 max-w-2xl text-sm">
              Your money and units on ArdaNova, in one place. Units are what a
              project gives you for working on it or backing it; you can sell
              them for money in your balance. Holding units is not a share,
              ownership, or a vote in the project.
            </p>
          </div>
          <div className="flex flex-wrap gap-2">
            <Button asChild className="min-h-11 rounded-none">
              <Link href="/portfolio/add-funds">
                <Plus className="mr-2 h-4 w-4" />
                Add funds
              </Link>
            </Button>
            <Button asChild variant="outline" className="min-h-11 rounded-none">
              <Link href="/swap">
                <Coins className="mr-2 h-4 w-4" />
                Sell units
                <ArrowUpRight className="ml-2 h-4 w-4" />
              </Link>
            </Button>
            <Button asChild variant="outline" className="min-h-11 rounded-none">
              <Link href="/portfolio/withdraw">
                <Banknote className="mr-2 h-4 w-4" />
                Withdraw money
                <ArrowUpRight className="ml-2 h-4 w-4" />
              </Link>
            </Button>
          </div>
        </header>

        <section
          aria-labelledby="portfolio-summary-heading"
          className="space-y-3"
        >
          <div className="flex items-end justify-between gap-3">
            <div>
              <p className="text-muted-foreground font-mono text-[10px] tracking-[0.2em] uppercase">
                Platform record
              </p>
              <h2
                id="portfolio-summary-heading"
                className="text-xl font-black uppercase"
              >
                Portfolio summary
              </h2>
            </div>
            {portfolioLoading && <Loader2 className="h-5 w-5 animate-spin" />}
          </div>

          {portfolioError ? (
            <div
              role="status"
              className="border-destructive bg-destructive/10 border-2 p-5"
            >
              <p className="text-destructive text-sm">
                Portfolio records could not be loaded. No balance or valuation
                claims are shown.
              </p>
            </div>
          ) : ardaError ? null : (
            // No totals while the balance read fails: a $0.00 beside "Not available" reads as a zero balance.
            <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
              <SummaryCard
                label="Balance records"
                value={portfolioLoading ? "—" : formatInteger(holdings.length)}
                icon={<Layers3 className="h-4 w-4" />}
                detail="Project and platform balance records held for you."
              />
              <SummaryCard
                label="Recorded total USD"
                value={
                  portfolioLoading || !portfolio
                    ? "—"
                    : formatUsd(portfolio.totalPortfolioValueUsd)
                }
                icon={<CircleDollarSign className="h-4 w-4" />}
                detail="The platform's total figure; not a sum of the cards below."
              />
              <SummaryCard
                label="Recorded liquid USD"
                value={
                  portfolioLoading || !portfolio
                    ? "—"
                    : formatUsd(portfolio.totalLiquidValueUsd)
                }
                icon={<Banknote className="h-4 w-4" />}
                detail="Value currently marked as available to use."
              />
              <SummaryCard
                label="Recorded locked USD"
                value={
                  portfolioLoading || !portfolio
                    ? "—"
                    : formatUsd(portfolio.totalLockedValueUsd)
                }
                icon={<Lock className="h-4 w-4" />}
                detail="Value currently marked as locked."
              />
            </div>
          )}

          <div
            className={`border-2 p-5 ${
              ardaError && !platformUnitMissing
                ? "border-destructive bg-destructive/10"
                : "border-border bg-muted/20"
            }`}
          >
            <div className="flex flex-wrap items-end justify-between gap-4">
              <div className="min-w-0 break-words">
                <p className="text-muted-foreground font-mono text-[10px] tracking-[0.2em] uppercase">
                  Your balance
                </p>
                <p className="text-foreground mt-2 font-mono text-2xl font-bold">
                  {ardaLoading
                    ? "—"
                    : ardaError
                      ? "Not available"
                      : ardaBalance
                        ? `${formatInteger(ardaBalance.availableBalance)} ARDA ready to use`
                        : "Not available"}
                </p>
                <p className="text-muted-foreground mt-1 text-xs">
                  ARDA is the unit ArdaNova keeps your balance in: $1 adds 100
                  ARDA.
                </p>
                <p className="text-muted-foreground mt-1 text-xs">
                  {ardaError
                    ? platformUnitMissing
                      ? "Balances appear once the platform token is set up."
                      : "We couldn’t read your balance just now. This is not a zero balance — nothing has changed."
                    : ardaBalance
                      ? `${formatInteger(ardaBalance.balance)} ARDA in total, including anything still held after a recent backing.`
                      : "Nothing to show yet. Add funds to start backing projects."}
                </p>
                <p role="status" className="text-muted-foreground mt-1 text-xs">
                  {!balanceRetried
                    ? ""
                    : ardaFetching
                      ? "Checking your balance…"
                      : ardaError
                        ? platformUnitMissing
                          ? "Balances appear once the platform token is set up."
                          : "Still couldn’t read your balance. Nothing has changed."
                        : "Your balance is up to date."}
                </p>
              </div>
              <div className="flex gap-2">
                {ardaError && (
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    disabled={ardaFetching}
                    aria-busy={ardaFetching}
                    onClick={() => {
                      setBalanceRetried(true);
                      void refetchArdaBalance();
                    }}
                  >
                    {ardaFetching ? "Checking…" : "Try again"}
                  </Button>
                )}
                <Button asChild size="sm" className="rounded-none">
                  <Link href="/portfolio/add-funds">
                    <Plus className="mr-2 h-4 w-4" />
                    Add funds
                  </Link>
                </Button>
              </div>
            </div>
          </div>
        </section>

        <section aria-labelledby="holdings-heading" className="space-y-4">
          <div className="border-border flex items-center justify-between border-b pb-2">
            <h2
              id="holdings-heading"
              className="font-mono text-sm tracking-widest uppercase"
            >
              Your balances
            </h2>
            {!portfolioLoading && !portfolioError && (
              <Badge variant="outline" size="sm">
                {holdings.length} record{holdings.length === 1 ? "" : "s"}
              </Badge>
            )}
          </div>

          {portfolioLoading ? (
            <div className="flex justify-center py-12">
              <Loader2 className="text-primary h-6 w-6 animate-spin" />
            </div>
          ) : portfolioError ? null : holdings.length === 0 ? (
            <div className="border-border border-2 border-dashed p-8 text-center">
              <p className="text-muted-foreground font-mono text-sm">
                No balance records were returned.
              </p>
            </div>
          ) : (
            // Holdings renders a resolvable project label and never a truncated identifier. The
            // card it replaced abbreviated a database id as "abcd1234…ef5678", which reads to a
            // non-crypto sponsor exactly like a wallet address they are supposed to understand.
            // The platform balance is not repeated here; it has its own section above.
            <Holdings
              holdings={holdings}
              onViewPayoutStatus={viewPayoutStatus}
            />
          )}
        </section>

        <section aria-labelledby="payout-records-heading" className="space-y-4">
          <div className="border-border border-b pb-3">
            <p className="text-primary font-mono text-[10px] tracking-[0.2em] uppercase">
              Started is not the same as finished
            </p>
            <h2
              id="payout-records-heading"
              className="mt-1 text-xl font-black uppercase"
            >
              Sales of your units
            </h2>
          </div>

          {!payoutsLoading && !payoutsError && (
            <div className="grid gap-3 sm:grid-cols-2">
              <SummaryCard
                label="Still going through (USD)"
                value={formatUsd(payoutSummary.submittedUsd)}
                icon={<PauseCircle className="h-4 w-4" />}
                detail={`${payoutSummary.pendingCount} sale${payoutSummary.pendingCount === 1 ? " has" : "s have"} not finished yet. Don't count this money as yours until it has.`}
              />
              <SummaryCard
                label="Marked finished (USD)"
                value={formatUsd(payoutSummary.completedRecordUsd)}
                icon={<CircleDollarSign className="h-4 w-4" />}
                detail="Our record says these sales finished. We don't yet double-check each one against the money that arrived, so treat this as our record, not a bank statement."
              />
            </div>
          )}

          {payoutsLoading ? (
            <div className="flex justify-center py-8">
              <Loader2 className="text-primary h-6 w-6 animate-spin" />
            </div>
          ) : payoutsError ? (
            <div
              role="status"
              className="border-destructive bg-destructive/10 border-2 p-5"
            >
              <p className="text-destructive text-sm">
                We couldn&apos;t load your sales just now, so no totals are
                shown. This does not mean there are none, and nothing has
                changed.
              </p>
            </div>
          ) : !payouts?.length ? (
            <div className="border-border border-2 border-dashed p-8 text-center">
              <p className="text-muted-foreground font-mono text-sm">
                You have not sold any units yet.
              </p>
            </div>
          ) : (
            <div className="border-border overflow-x-auto border-2">
              <table className="w-full min-w-[46rem] border-collapse">
                <caption className="sr-only">
                  Sales of your units and where each one is
                </caption>
                <thead className="border-border bg-muted/30 border-b">
                  <tr>
                    {["Started", "Units", "Recorded USD", "Status"].map(
                      (column) => (
                        <th
                          key={column}
                          scope="col"
                          className="text-muted-foreground px-4 py-3 text-left font-mono text-[10px] font-normal tracking-widest uppercase"
                        >
                          {column}
                        </th>
                      ),
                    )}
                  </tr>
                </thead>
                <tbody>
                  {payouts.map((payout) => (
                    <tr
                      key={payout.id}
                      className="border-border border-b last:border-b-0"
                    >
                      <td className="text-muted-foreground px-4 py-3 font-mono text-xs">
                        {formatDate(payout.requestedAt)}
                      </td>
                      <td className="px-4 py-3 font-mono text-xs">
                        {formatInteger(payout.sourceTokenAmount)}
                      </td>
                      <td className="px-4 py-3 font-mono text-xs">
                        {payout.usdAmount === null
                          ? "Not recorded"
                          : formatUsd(payout.usdAmount)}
                      </td>
                      <td className="px-4 py-3">
                        <Badge
                          variant={statusBadgeVariant[payout.status]}
                          size="sm"
                        >
                          {payoutStageLabel[payout.status]}
                        </Badge>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>
        {session?.user?.id ? (
          <CommercialCenter expectedSubject={session.user.id} />
        ) : null}
      </div>
    </div>
  );
}

function SummaryCard({
  label,
  value,
  detail,
  icon,
}: {
  label: string;
  value: string;
  detail: string;
  icon: ReactNode;
}) {
  return (
    <Card className="border-border rounded-none border-2" padding="sm">
      <CardContent className="space-y-2 p-0">
        <p className="text-muted-foreground flex items-center gap-2 font-mono text-[10px] tracking-widest uppercase">
          {icon}
          {label}
        </p>
        <p className="text-foreground font-mono text-xl font-bold">{value}</p>
        <p className="text-muted-foreground text-xs">{detail}</p>
      </CardContent>
    </Card>
  );
}
