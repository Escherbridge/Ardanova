import type { Metadata } from "next";

import { MarketView } from "~/components/market";

export const metadata: Metadata = { title: "Market" };

/** The market on its own route; Home's Feed | Market switch is the way in, so no navigation links here. */
export default function MarketPage() {
  return (
    <div className="mx-auto max-w-5xl space-y-6 py-6 sm:py-10">
      <h1 className="page-title">Market</h1>
      <MarketView />
    </div>
  );
}
