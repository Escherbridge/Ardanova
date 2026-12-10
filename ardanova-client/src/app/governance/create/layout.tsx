import type { Metadata } from "next";

export const metadata: Metadata = { title: "New proposal" };

export default function CreateProposalLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return children;
}
