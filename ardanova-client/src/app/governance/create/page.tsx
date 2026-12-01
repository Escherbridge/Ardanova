"use client";

import Link from "next/link";
import { ArrowRight, Folder } from "lucide-react";

import { Button } from "~/components/ui/button";
import { PageFrame } from "~/components/ui/page-frame";
import { PageHeader } from "~/components/ui/page-header";
import { QueryRegion } from "~/components/ui/query-region";
import { api } from "~/trpc/react";

/** Proposals are written on a project's Proposals tab, so starting one means choosing the project first. */
export default function StartProposalPage() {
  const projectsQuery = api.project.getMyMemberships.useQuery();

  return (
    <PageFrame variant="canvas" className="space-y-4 px-4 pt-4">
      <PageHeader
        title="Start a proposal"
        actions={
          <Button variant="outline" asChild>
            <Link href="/governance">Back to governance</Link>
          </Button>
        }
      />
      <QueryRegion
        query={projectsQuery}
        label="your projects"
        empty={{
          title: "You are not in a project yet",
          description: "A proposal belongs to a project you are part of.",
          action: (
            <Button asChild>
              <Link href="/projects">Browse projects</Link>
            </Button>
          ),
        }}
      >
        {(projects) => (
          <section aria-labelledby="proposal-project-heading">
            <h2 id="proposal-project-heading" className="mb-3 font-bold">
              Choose the project
            </h2>
            <ul className="border-border divide-border divide-y-2 border-2">
              {projects.map((project) => (
                <li key={project.id}>
                  <Link
                    href={`/projects/${project.slug ?? project.id}?tab=proposals`}
                    className="hover:bg-secondary focus-visible:outline-ring flex min-h-14 items-center gap-3 px-4 py-3 focus-visible:outline-2 focus-visible:-outline-offset-2"
                  >
                    <Folder className="size-4 shrink-0" aria-hidden="true" />
                    <span className="min-w-0 flex-1 truncate font-medium">
                      {project.title}
                    </span>
                    <ArrowRight
                      className="size-4 shrink-0"
                      aria-hidden="true"
                    />
                  </Link>
                </li>
              ))}
            </ul>
          </section>
        )}
      </QueryRegion>
    </PageFrame>
  );
}
