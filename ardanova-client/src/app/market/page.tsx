import type { Metadata } from "next";

import { MarketView } from "~/components/market";
import { PageFrame } from "~/components/ui/page-frame";
import { PageHeader } from "~/components/ui/page-header";

export const metadata: Metadata = { title: "Market" };

/** The market on its own route; Home's Feed | Market switch is the way in, so no navigation links here. */
export default function MarketPage() {
  return (
    <PageFrame className="py-6 sm:py-10">
      <PageHeader title="Market" />
      <MarketView />
    </PageFrame>
  );
}
