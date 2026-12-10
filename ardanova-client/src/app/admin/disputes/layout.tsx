import type { Metadata } from "next";

export const metadata: Metadata = { title: "Dispute resolution" };

export default function AdminDisputesLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return children;
}
