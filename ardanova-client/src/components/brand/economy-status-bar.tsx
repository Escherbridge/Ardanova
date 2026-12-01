import { Suspense } from "react";

import { EconomyStatus } from "~/components/brand/economy-status";
import { readEconomyMode } from "~/lib/health/economy-mode";

export async function ResolvedEconomyStatus() {
  return <EconomyStatus mode={await readEconomyMode(process.env.API_URL)} />;
}

/** Practice-mode line for signed-in pages that handle funds; streams as simulated, drops only on "live". */
export function EconomyStatusBar() {
  return (
    <div className="pt-4">
      <Suspense fallback={<EconomyStatus mode="simulated" />}>
        <ResolvedEconomyStatus />
      </Suspense>
    </div>
  );
}
