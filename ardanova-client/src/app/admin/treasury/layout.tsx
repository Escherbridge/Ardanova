import type { Metadata } from "next";

export const metadata: Metadata = { title: "Treasury" };

export default function AdminTreasuryLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return children;
}
