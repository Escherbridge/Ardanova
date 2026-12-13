import type { Metadata } from "next";

import { PaymentsNoticeBar } from "~/components/brand/payments-notice";

export const metadata: Metadata = { title: "Payouts" };

export default function PayoutsSettingsLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return (
    <>
      <PaymentsNoticeBar />
      {children}
    </>
  );
}
