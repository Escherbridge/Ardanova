import Link from "next/link";
import { Suspense } from "react";

import { readEconomyMode, type EconomyMode } from "~/lib/health/economy-mode";

type NoticeOptions = {
  includeAzoa?: boolean;
  includeLegalAdvice?: boolean;
};

/** Quiet footer notice; the sandbox claim shows only when the backend reports "simulated". */
export function SimulationNoticeView({
  mode,
  includeAzoa = false,
  includeLegalAdvice = false,
}: NoticeOptions & { mode: EconomyMode }) {
  const simulated = mode === "simulated";

  return (
    <aside
      aria-label={simulated ? "Sandbox and legal notice" : "Legal notice"}
      className="text-muted-foreground border-t border-black/30 pt-5 text-sm leading-relaxed"
    >
      <p>
        {simulated ? (
          <>
            <span className="text-foreground font-mono text-xs font-semibold tracking-[0.12em] uppercase">
              Sandbox / Demo Environment (ECONOMY: SIMULATED)
            </span>{" "}
            —{" "}
          </>
        ) : null}
        Platform records inside the hosted ArdaNova workspace do not
        automatically create legal ownership, equity, or payment rights.
        {includeLegalAdvice
          ? " Pattern guides and statutory examples are engineering references, not legal advice."
          : null}{" "}
        See{" "}
        <Link className="underline underline-offset-4" href="/terms">
          Terms of use
        </Link>{" "}
        for governing Idaho terms.
        {includeAzoa ? (
          <>
            {" "}
            Companion workflow engine{" "}
            <a
              className="underline underline-offset-4"
              href="https://azoa.ardanova.com/workflows"
            >
              AZOA
            </a>
            {simulated
              ? " likewise demonstrates simulated workflow payloads in its hosted demo."
              : "."}
          </>
        ) : null}
      </p>
    </aside>
  );
}

/** Server component: reads the backend economy mode like the home banner. */
export async function ResolvedSimulationNotice(props: NoticeOptions) {
  const mode = await readEconomyMode(process.env.API_URL);
  return <SimulationNoticeView mode={mode} {...props} />;
}

/** Neutral notice streams first; the sandbox claim only replaces it once /health says "simulated". */
export function SimulationNotice(props: NoticeOptions) {
  return (
    <Suspense fallback={<SimulationNoticeView mode="unknown" {...props} />}>
      <ResolvedSimulationNotice {...props} />
    </Suspense>
  );
}
