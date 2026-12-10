import type { Metadata } from "next";

export const metadata: Metadata = { title: "My tasks" };

export default function DashboardTasksLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return <div className="w-full">{children}</div>;
}
