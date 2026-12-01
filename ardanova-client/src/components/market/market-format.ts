import { formatNoteAge } from "~/components/feed/field-note-audience";
import type { MarketEconomy, MarketRow } from "~/lib/contracts/market-contract";
import { humanizeCode } from "~/lib/taxonomy/labels";

/** Shown wherever a figure does not exist yet; never a zero, never a placeholder dash. */
export const UNAVAILABLE = "Unavailable";

const countFormat = new Intl.NumberFormat("en-US");
const dollarFormat = new Intl.NumberFormat("en-US", {
  style: "currency",
  currency: "USD",
  maximumFractionDigits: 0,
});

export function formatCount(value: number): string {
  return countFormat.format(value);
}

export function formatDollars(value: number): string {
  return dollarFormat.format(value);
}

/** "No target" when the project declared no ask, so a missing figure never reads as 0%. */
export function formatPercent(percent: number | null): string {
  if (percent === null) return "No target";
  return `${percent > 0 && percent < 10 ? percent.toFixed(1) : Math.round(percent)}%`;
}

/** "$5,000 of $10,000", or what is known when one side is missing. */
export function formatRaise(funding: MarketRow["funding"]): string {
  if (funding.raised === null) return UNAVAILABLE;
  if (funding.target === null) return `${formatDollars(funding.raised)} raised`;
  return `${formatDollars(funding.raised)} of ${formatDollars(funding.target)}`;
}

const EVENT_LABELS: Readonly<Record<string, string>> = {
  PROJECT_LAUNCHED: "Launched",
  PROJECT_UPDATE: "Update",
  MILESTONE: "Milestone",
  FUNDING_PROGRESS: "Funding mark",
};

export function describeEvent(type: string): string {
  return Object.hasOwn(EVENT_LABELS, type)
    ? EVENT_LABELS[type]!
    : humanizeCode(type);
}

/** The newest event as one line, or the plain statement that nothing has been recorded. */
export function describeLatest(activity: MarketRow["activity"]): string {
  if (!activity.lastEventType || !activity.lastEventAt)
    return "No activity yet";
  return `${describeEvent(activity.lastEventType)}, ${formatNoteAge(activity.lastEventAt)}`;
}

export function describeCounts(activity: MarketRow["activity"]): string {
  return `${activity.events24h} in 24 h, ${activity.events7d} in 7 d`;
}

/** "350 of 1,000 units left". */
export function describeSupply(token: MarketRow["token"]): string {
  if (token.remaining === null)
    return `${formatCount(token.totalSupply)} units in all`;
  return `${formatCount(token.remaining)} of ${formatCount(token.totalSupply)} units left`;
}

/** The viewer's own quote, said to be theirs and a quote, never a price. */
export function describeQuote(
  quote: NonNullable<MarketRow["yourQuote"]>,
): string {
  return `Your last quote ${quote.perUnit} ${quote.currencyCode} per unit, ${formatNoteAge(quote.quotedAt)}`;
}

/** The project's declared raise price, said to be an offer. */
export function describeOffer(offerPerUnit: number): string {
  return `Offer ${dollarFormat.format(offerPerUnit)} per unit`;
}

export const ECONOMY_NOTES: Readonly<
  Record<MarketEconomy, { label: string; note: string }>
> = {
  simulated: {
    label: "Practice economy",
    note: "Units and amounts here are practice records, not money.",
  },
  testnet: {
    label: "Test network",
    note: "Units here live on a test network and carry no real value.",
  },
  live: {
    label: "Live economy",
    note: "An offer is a project's declared price, not a price anyone traded at.",
  },
  unknown: {
    label: "Economy status unavailable",
    note: "Treat every figure here as a record, not as money.",
  },
};

/** Movers: tokens that gained funding marks in the last 7 days, biggest first. */
export function fundingMovers(rows: readonly MarketRow[], limit: number) {
  return rows
    .filter((row) => (row.funding.markChange7d ?? 0) > 0)
    .sort(
      (first, second) =>
        (second.funding.markChange7d ?? 0) - (first.funding.markChange7d ?? 0),
    )
    .slice(0, limit);
}

/** Milestones and funding marks, newest first. */
export function recentMilestones(rows: readonly MarketRow[], limit: number) {
  return rows
    .filter(
      (row) =>
        row.activity.lastEventAt !== null &&
        (row.activity.lastEventType === "MILESTONE" ||
          row.activity.lastEventType === "FUNDING_PROGRESS"),
    )
    .sort(
      (first, second) =>
        Date.parse(second.activity.lastEventAt!) -
        Date.parse(first.activity.lastEventAt!),
    )
    .slice(0, limit);
}

/** A project's own page, opened on its funding tab. */
export function projectHref(row: MarketRow): string {
  return `/projects/${encodeURIComponent(row.project.slug)}?tab=funding`;
}
