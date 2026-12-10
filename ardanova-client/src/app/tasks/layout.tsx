import type { Metadata } from "next";
import AuthenticatedLayout from "~/components/layouts/authenticated-layout";

export const metadata: Metadata = { title: "Tasks" };

export default async function TasksLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return <AuthenticatedLayout wide>{children}</AuthenticatedLayout>;
}
