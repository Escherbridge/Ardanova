import type { MarketRow } from "~/lib/contracts/market-contract";

const WIDTH = 56;
const HEIGHT = 16;

/** Funding marks over time as a step line; drawn only when at least two marks were really recorded. */
export function MarkSparkline({
  history,
}: {
  history: MarketRow["funding"]["markHistory"];
}) {
  if (history.length < 2) return null;

  const times = history.map((point) => Date.parse(point.at));
  const first = Math.min(...times);
  const span = Math.max(...times) - first;
  const points = history.map((point, index) => {
    const x = span > 0 ? ((times[index]! - first) / span) * WIDTH : index;
    const y = HEIGHT - (point.mark / 100) * HEIGHT;
    return [x, y] as const;
  });
  const path = points
    .map(([x, y], index) =>
      index === 0
        ? `M${x.toFixed(1)} ${y.toFixed(1)}`
        : `H${x.toFixed(1)} V${y.toFixed(1)}`,
    )
    .join(" ");
  const marks = history.map((point) => `${point.mark}%`).join(", then ");

  return (
    <svg
      role="img"
      aria-label={`Funding marks reached: ${marks}`}
      viewBox={`0 0 ${WIDTH} ${HEIGHT}`}
      width={WIDTH}
      height={HEIGHT}
      className="text-system"
    >
      <path d={path} fill="none" stroke="currentColor" strokeWidth={1.5} />
    </svg>
  );
}
