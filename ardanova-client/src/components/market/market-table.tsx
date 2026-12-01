"use client";

import Link from "next/link";

import { StateBadge, type StateTone } from "~/components/ui/state-badge";
import type { MarketRow, MarketSort } from "~/lib/contracts/market-contract";
import { humanizeCode } from "~/lib/taxonomy/labels";
import { cn } from "~/lib/utils";

import {
  UNAVAILABLE,
  describeCounts,
  describeLatest,
  describeOffer,
  describeQuote,
  describeSupply,
  formatCount,
  formatPercent,
  formatRaise,
  projectHref,
} from "./market-format";
import { MarkSparkline } from "./market-sparkline";

const SORTABLE_COLUMNS: ReadonlyArray<{
  sort: MarketSort;
  label: string;
  align: "left" | "right";
}> = [
  { sort: "funding", label: "Funding", align: "right" },
  { sort: "holders", label: "Holders", align: "right" },
  { sort: "activity", label: "Latest", align: "left" },
];

const headerCell =
  "bg-background text-muted-foreground border-foreground sticky top-[4.25rem] z-10 border-b-2 px-3 py-2 font-mono text-xs font-semibold tracking-[0.08em] uppercase";

/** Dense token table from md up; below md each row stacks into the project line and three numbers. */
export function MarketTable({
  rows,
  sort,
  onSortChange,
  busy,
}: {
  rows: readonly MarketRow[];
  sort: MarketSort;
  onSortChange: (sort: MarketSort) => void;
  busy?: boolean;
}) {
  return (
    <table
      aria-busy={busy || undefined}
      className="block w-full border-collapse text-sm md:table"
    >
      <caption className="sr-only">Project tokens</caption>
      <thead className="hidden md:table-header-group">
        <tr>
          <th scope="col" className={cn(headerCell, "text-left")}>
            Project
          </th>
          {SORTABLE_COLUMNS.map((column) => (
            <SortHeader
              key={column.sort}
              column={column}
              active={sort === column.sort}
              onSortChange={onSortChange}
            />
          ))}
          <th scope="col" className={cn(headerCell, "text-right")}>
            Price
          </th>
        </tr>
      </thead>
      <tbody className="block md:table-row-group">
        {rows.map((row) => (
          <MarketRowView key={row.project.id} row={row} />
        ))}
      </tbody>
    </table>
  );
}

function SortHeader({
  column,
  active,
  onSortChange,
}: {
  column: (typeof SORTABLE_COLUMNS)[number];
  active: boolean;
  onSortChange: (sort: MarketSort) => void;
}) {
  return (
    <th
      scope="col"
      aria-sort={active ? "descending" : "none"}
      className={cn(
        headerCell,
        column.align === "right" ? "text-right" : "text-left",
      )}
    >
      <button
        type="button"
        onClick={() => onSortChange(column.sort)}
        className="hover:text-foreground focus-visible:outline-ring inline-flex min-h-11 items-center gap-1 uppercase focus-visible:outline-3 focus-visible:outline-offset-2"
      >
        {column.label}
        <span aria-hidden="true">{active ? "↓" : ""}</span>
      </button>
    </th>
  );
}

/** Stage as a tone; a stage this client does not know reads as neutral. */
function stageTone(stage: string): StateTone {
  switch (stage) {
    case "FUNDED":
    case "COMPLETED":
      return "success";
    case "SEEKING_SUPPORT":
    case "IN_PROGRESS":
      return "system";
    case "CANCELLED":
      return "danger";
    default:
      return "neutral";
  }
}

const rowCell = "block px-3 md:table-cell md:py-3 md:align-top";
const statLabel =
  "text-muted-foreground block font-mono text-xs uppercase md:hidden";

function MarketRowView({ row }: { row: MarketRow }) {
  const { project, token, funding, activity, yourQuote } = row;
  return (
    <tr className="border-border hover:bg-secondary relative grid grid-cols-3 gap-x-3 gap-y-2 border-b py-3 md:table-row md:py-0">
      <td className={cn(rowCell, "col-span-3 md:col-span-1")}>
        <Link
          href={projectHref(row)}
          className="focus-visible:outline-ring font-semibold after:absolute after:inset-0 hover:underline focus-visible:outline-3 focus-visible:outline-offset-2"
        >
          {project.name}
        </Link>
        <span className="text-muted-foreground mt-1 flex flex-wrap items-center gap-x-2 gap-y-1 font-mono text-xs">
          <span>{token.symbol}</span>
          <StateBadge tone={stageTone(project.stage)}>
            {humanizeCode(project.stage)}
          </StateBadge>
        </span>
        <span className="text-muted-foreground mt-1 hidden text-xs md:block">
          {describeSupply(token)}
        </span>
      </td>
      <td className={cn(rowCell, "md:text-right")}>
        <span className={statLabel}>Funding</span>
        {row.amountsWithheld ? (
          <>
            <span className="font-semibold">Withheld</span>
            <span className="text-muted-foreground hidden text-xs md:block">
              Fewer than 3 holders
            </span>
          </>
        ) : (
          <>
            <span className="font-mono font-semibold tabular-nums">
              {formatPercent(funding.percent)}
            </span>
            <span className="text-muted-foreground hidden text-xs md:block">
              {formatRaise(funding)}
            </span>
          </>
        )}
        {funding.markChange7d !== null && funding.markChange7d > 0 ? (
          <span className="text-muted-foreground hidden font-mono text-xs tabular-nums md:block">
            +{funding.markChange7d} points in 7 d
          </span>
        ) : null}
        <span className="mt-1 hidden justify-end md:flex">
          <MarkSparkline history={funding.markHistory} />
        </span>
      </td>
      <td className={cn(rowCell, "md:text-right")}>
        <span className={statLabel}>Holders</span>
        <span className="font-mono font-semibold tabular-nums">
          {formatCount(row.holders)}
        </span>
      </td>
      <td className={rowCell}>
        <span className={statLabel}>Latest</span>
        <span>{describeLatest(activity)}</span>
        <span className="text-muted-foreground hidden text-xs md:block">
          {describeCounts(activity)}
        </span>
      </td>
      <td className="hidden px-3 md:table-cell md:py-3 md:text-right md:align-top">
        {funding.offerPerUnit === null && !yourQuote ? (
          <span className="text-muted-foreground">{UNAVAILABLE}</span>
        ) : (
          <>
            {funding.offerPerUnit !== null ? (
              <span className="block text-xs">
                {describeOffer(funding.offerPerUnit)}
              </span>
            ) : null}
            {yourQuote ? (
              <span className="text-muted-foreground block text-xs">
                {describeQuote(yourQuote)}
              </span>
            ) : null}
          </>
        )}
      </td>
    </tr>
  );
}
