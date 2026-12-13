import { Suspense, type ReactNode } from "react";

import { readEconomyMode, type EconomyMode } from "~/lib/health/economy-mode";

export const PAYMENTS_UNAVAILABLE = "Payments are temporarily unavailable.";

/** Fail-closed: only a "live" economy is silent; unknown, disabled, mismatched and testnet read as unavailable. */
export function PaymentsNotice({ mode }: { mode: EconomyMode }) {
  if (mode === "live") return null;
  return (
    <p role="status" className="text-foreground text-sm font-semibold">
      {PAYMENTS_UNAVAILABLE}
    </p>
  );
}

export async function ResolvedPaymentsNotice() {
  return <PaymentsNotice mode={await readEconomyMode(process.env.API_URL)} />;
}

/** Notice for signed-in pages that handle funds; streams as unavailable and drops only on "live". */
export function PaymentsNoticeBar() {
  return (
    <div className="pt-4">
      <Suspense fallback={<PaymentsNotice mode="simulated" />}>
        <ResolvedPaymentsNotice />
      </Suspense>
    </div>
  );
}

export async function ResolvedPaymentsGate({
  children,
}: {
  children: ReactNode;
}) {
  const mode = await readEconomyMode(process.env.API_URL);
  return mode === "live" ? <>{children}</> : <PaymentsNotice mode={mode} />;
}

/** Renders children (the add-funds action) only once the economy is confirmed live. */
export function PaymentsGate({ children }: { children: ReactNode }) {
  return (
    <Suspense fallback={<PaymentsNotice mode="simulated" />}>
      <ResolvedPaymentsGate>{children}</ResolvedPaymentsGate>
    </Suspense>
  );
}
