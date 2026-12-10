import type { Metadata } from "next";
import { redirect } from "next/navigation";

export const metadata: Metadata = { title: "Create" };

/**
 * Single create path: multi-step wizard at /projects/create.
 * Dashboard and nav links still use /dashboard/create for discoverability.
 */
export default function CreateProjectPage() {
  redirect("/projects/create");
}
