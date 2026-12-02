import type { EconomyMode } from "~/lib/health/economy-mode";

const STATUS_COPY: Record<Exclude<EconomyMode, "live">, string> = {
  simulated: "Practice mode: nothing here has real value.",
  testnet: "Practice mode on the test network: funds here have no real value.",
};

/** One-line economy status; absent only when the backend reports a live economy. */
export function EconomyStatus({ mode }: { mode: EconomyMode }) {
  if (mode === "live") return null;

  return (
    <p
      role="status"
      className="text-foreground font-mono text-xs font-semibold tracking-[0.12em] uppercase"
    >
      {STATUS_COPY[mode]}
    </p>
  );
}
