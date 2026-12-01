import type { Metadata } from "next";

import { EconomyStatusBar } from "~/components/brand/economy-status-bar";

export const metadata: Metadata = { title: "Payouts" };

export default function PayoutsSettingsLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return (
    <>
      <EconomyStatusBar />
      {children}
    </>
  );
}
