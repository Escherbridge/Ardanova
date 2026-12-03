"use client";
import { useState } from "react";
import Link from "next/link";
import { Plus } from "lucide-react";
import { Button } from "~/components/ui/button";
import {
  isPlatformUnitMissing,
  type PlatformUnitMissing,
} from "~/lib/platform-unit";

type ArdaBalance = { availableBalance: number; balance: number };

function formatInteger(value: number): string {
  return new Intl.NumberFormat("en-US", { maximumFractionDigits: 0 }).format(
    value,
  );
}

/** The member's ARDA balance: a number, nothing yet, "not on this network yet" (platform unit not created), or a retryable read failure. */
export function ArdaBalanceCard({
  balance,
  isLoading,
  isFetching,
  hasError,
  onRetry,
}: {
  balance: ArdaBalance | PlatformUnitMissing | null | undefined;
  isLoading: boolean;
  isFetching: boolean;
  hasError: boolean;
  onRetry: () => void;
}) {
  const [retried, setRetried] = useState(false);
  const unitMissing = isPlatformUnitMissing(balance);
  const amount = unitMissing ? null : balance;
  return (
    <div
      className={`border-2 p-5 ${
        hasError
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
            {isLoading
              ? "\u2014"
              : hasError
                ? "Not available"
                : unitMissing
                  ? "Balances are not available yet."
                  : amount
                    ? `${formatInteger(amount.availableBalance)} ARDA ready to use`
                    : "Not available"}
          </p>
          {unitMissing ? null : (
            <p className="text-muted-foreground mt-1 text-xs">
              ARDA is the unit ArdaNova keeps your balance in: $1 adds 100 ARDA.
            </p>
          )}
          <p className="text-muted-foreground mt-1 text-xs">
            {hasError
              ? "We couldn\u2019t read your balance just now. This is not a zero balance \u2014 nothing has changed."
              : unitMissing
                ? "Your balance will appear here once they are."
                : amount
                  ? `${formatInteger(amount.balance)} ARDA in total, including anything still held after a recent backing.`
                  : "Nothing to show yet. Add funds to start backing projects."}
          </p>
          <p role="status" className="text-muted-foreground mt-1 text-xs">
            {!retried
              ? ""
              : isFetching
                ? "Checking your balance\u2026"
                : hasError
                  ? "Still couldn\u2019t read your balance. Nothing has changed."
                  : "Your balance is up to date."}
          </p>
        </div>
        <div className="flex gap-2">
          {hasError ? (
            <Button
              type="button"
              variant="outline"
              size="sm"
              disabled={isFetching}
              aria-busy={isFetching}
              onClick={() => {
                setRetried(true);
                onRetry();
              }}
            >
              {isFetching ? "Checking\u2026" : "Try again"}
            </Button>
          ) : null}
          {unitMissing ? null : (
            <Button asChild size="sm" className="rounded-none">
              <Link href="/portfolio/add-funds">
                <Plus className="mr-2 h-4 w-4" />
                Add funds
              </Link>
            </Button>
          )}
        </div>
      </div>
    </div>
  );
}
