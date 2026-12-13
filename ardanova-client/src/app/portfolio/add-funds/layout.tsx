import type { Metadata } from "next";

import { PaymentsGate } from "~/components/brand/payments-notice";

export const metadata: Metadata = { title: "Add funds" };

export default function AddFundsLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return <PaymentsGate>{children}</PaymentsGate>;
}
