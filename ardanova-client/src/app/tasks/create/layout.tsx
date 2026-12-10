import type { Metadata } from "next";

export const metadata: Metadata = { title: "Create task" };

export default function CreateTaskLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return children;
}
