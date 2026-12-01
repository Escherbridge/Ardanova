"use client";
import { useSession } from "next-auth/react";
import { api } from "~/trpc/react";
import { Button } from "~/components/ui/button";

const OPEN_STATES = new Set(["pending", "submitted"]);

/** The member's own unresolved cash-out and a read-only re-check: it never cancels (cancelling is left to support). */
export function OpenCashOutCheck() {
  const { data: session } = useSession();
  const expectedSubject = session?.user?.id ?? "";
  const history = api.money.cashOutHistory.useQuery(
    { expectedSubject },
    { enabled: Boolean(expectedSubject), retry: false },
  );
  const open = history.data?.find(
    (row) =>
      Boolean(row.requestKey) &&
      row.needsReview !== true &&
      OPEN_STATES.has(row.intentState ?? ""),
  );
  if (!open) return null;

  return (
    <section className="space-y-2">
      <p role="status">{open.statusMessage}</p>
      <Button
        type="button"
        variant="outline"
        className="min-h-11"
        disabled={history.isFetching}
        onClick={() => void history.refetch()}
      >
        Check again
      </Button>
      {history.error ? (
        <p role="alert" className="text-destructive text-sm">
          We could not check right now. Try again shortly.
        </p>
      ) : null}
    </section>
  );
}
