"use client";
import { useSession } from "next-auth/react";
import { api } from "~/trpc/react";
import { Button } from "~/components/ui/button";

const OPEN_STATES = new Set(["pending", "submitted"]);

/** The member's own unresolved cash-out, with a way to ask where it stands when this browser no longer holds its saved key. */
export function OpenCashOutCheck() {
  const { data: session } = useSession();
  const expectedSubject = session?.user?.id ?? "";
  const history = api.money.cashOutHistory.useQuery(
    { expectedSubject },
    { enabled: Boolean(expectedSubject), retry: false },
  );
  const check = api.money.voidCashOut.useMutation({
    onSuccess: () => void history.refetch(),
  });
  const open = history.data?.find(
    (row) =>
      Boolean(row.requestKey) &&
      row.needsReview !== true &&
      OPEN_STATES.has(row.intentState ?? ""),
  );
  const notSent = check.data?.outcome === "voided";
  if (!open && !notSent) return null;

  return (
    <section className="space-y-2">
      {open?.requestKey ? (
        <>
          <p role="status">{open.statusMessage}</p>
          <Button
            type="button"
            variant="outline"
            className="min-h-11"
            disabled={check.isPending}
            onClick={() =>
              check.mutate({ expectedSubject, requestKey: open.requestKey! })
            }
          >
            Check again
          </Button>
        </>
      ) : null}
      {notSent ? (
        <p role="status">It was not sent. You can start a new cash-out.</p>
      ) : null}
      {check.error ? (
        <p role="alert" className="text-destructive text-sm">
          We could not check right now. Try again shortly.
        </p>
      ) : null}
    </section>
  );
}
