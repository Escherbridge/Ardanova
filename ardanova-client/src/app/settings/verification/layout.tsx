import type { Metadata } from "next";

import { PaymentsNoticeBar } from "~/components/brand/payments-notice";

export const metadata: Metadata = { title: "Verification" };

export default function VerificationSettingsLayout({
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
