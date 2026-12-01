import type { Metadata } from "next";

import { EconomyStatusBar } from "~/components/brand/economy-status-bar";

export const metadata: Metadata = { title: "Verification" };

export default function VerificationSettingsLayout({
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
