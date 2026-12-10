import type { Metadata } from "next";

export const metadata: Metadata = { title: "Profile" };

export default function DashboardProfileLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return children;
}
