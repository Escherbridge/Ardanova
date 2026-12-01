"use client";

import type { FieldNoteAudience } from "../field-note-audience";
import { api } from "~/trpc/react";

import type { ShareKind } from "./composer-kinds";

/** One thing of mine the composer can put in the feed. */
export interface ShareCandidate {
  /** `KIND:id`, unique across kinds. */
  key: string;
  kind: ShareKind;
  id: string;
  title: string;
  /** The audience the object itself is known to have; absent when the lists do not say. */
  audience?: FieldNoteAudience;
  /** Tasks only: the project the task belongs to. */
  projectId?: string;
}

const listOptions = {
  staleTime: 60_000,
  refetchOnWindowFocus: false,
  retry: false,
} as const;

/** Shop items and unassigned tasks are read per project; past this many projects the rest are left out of the list. */
const MAX_PROJECT_READS = 20;

const candidate = (
  kind: ShareKind,
  id: string,
  title: string,
  audience?: FieldNoteAudience,
  projectId?: string,
): ShareCandidate => ({
  key: `${kind}:${id}`,
  kind,
  id,
  title,
  audience,
  projectId,
});

/**
 * The member's own objects, each from the "mine" read its area already has: `project.getMyMemberships`,
 * `task.getMyTasks` (open ones, assigned to the member) plus `task.getAll {askable}` over their projects (open ones nobody
 * holds yet), `opportunity.getMyOpportunities`, `event.getMyEvents`, `guild.getMyMemberships`,
 * `governance.getMyProposals`, and `product.getByProjectId` over their projects (no member-wide product read exists).
 * Only the kinds in `kinds` are read.
 */
export function useShareCandidates(kinds: readonly ShareKind[]) {
  const wants = (kind: ShareKind) => kinds.includes(kind);

  const projects = api.project.getMyMemberships.useQuery(undefined, {
    ...listOptions,
    enabled: wants("PROJECT") || wants("PRODUCT") || wants("TASK"),
  });
  const tasks = api.task.getMyTasks.useQuery(
    { limit: 100 },
    { ...listOptions, enabled: wants("TASK") },
  );
  const opportunities = api.opportunity.getMyOpportunities.useQuery(undefined, {
    ...listOptions,
    enabled: wants("OPPORTUNITY"),
  });
  const events = api.event.getMyEvents.useQuery(undefined, {
    ...listOptions,
    enabled: wants("EVENT"),
  });
  const guilds = api.guild.getMyMemberships.useQuery(undefined, {
    ...listOptions,
    enabled: wants("GUILD"),
  });
  const proposals = api.governance.getMyProposals.useQuery(undefined, {
    ...listOptions,
    enabled: wants("PROPOSAL"),
  });

  const readableProjectIds = (projects.data ?? [])
    .slice(0, MAX_PROJECT_READS)
    .map((project) => project.id);
  const productProjectIds = wants("PRODUCT") ? readableProjectIds : [];
  const unassignedTaskProjectIds = wants("TASK") ? readableProjectIds : [];
  const unassignedTasks = api.useQueries((t) =>
    unassignedTaskProjectIds.map((projectId) =>
      t.task.getAll({ projectId, askable: true, limit: 100 }, listOptions),
    ),
  );
  const products = api.useQueries((t) =>
    productProjectIds.map((projectId) =>
      t.product.getByProjectId({ projectId }, listOptions),
    ),
  );

  const projectRows = projects.data;
  const taskRows = tasks.data?.items;
  const opportunityRows = opportunities.data;
  const eventRows = events.data;
  const guildRows = guilds.data;
  const proposalRows = proposals.data;
  const productRows = products.map((query) => query.data);
  const unassignedTaskRows = unassignedTasks.flatMap(
    (query) => query.data?.items ?? [],
  );

  // A list another part of the page already cached is not offered unless this picker asked for its kind.
  const candidates = [
    ...(wants("PROJECT") ? (projectRows ?? []) : []).map((project) =>
      candidate(
        "PROJECT",
        project.id,
        project.title,
        // A DRAFT's card stays hidden from outsiders until it is published.
        project.status === "DRAFT" ? "PROJECT_MEMBERS" : undefined,
      ),
    ),
    ...[...(taskRows ?? []), ...unassignedTaskRows]
      .filter((task) => task.status !== "COMPLETED")
      .map((task) =>
        candidate("TASK", task.id, task.title, undefined, task.projectId),
      ),
    ...(opportunityRows ?? []).map((row) =>
      candidate("OPPORTUNITY", row.id, row.title),
    ),
    ...(eventRows ?? []).map((row) => candidate("EVENT", row.id, row.title)),
    ...(guildRows ?? []).map((row) => candidate("GUILD", row.id, row.name)),
    ...(proposalRows ?? []).map((row) =>
      candidate("PROPOSAL", row.id, row.title),
    ),
    ...productRows.flatMap((rows) =>
      (rows ?? [])
        .filter((row) => row.isActive)
        .map((row) => candidate("PRODUCT", row.id, row.name)),
    ),
  ]
    .filter((row) => wants(row.kind))
    // A task I hold on a project I belong to arrives from both reads.
    .filter(
      (row, index, rows) =>
        rows.findIndex((other) => other.key === row.key) === index,
    );

  const lists: readonly {
    kind: ShareKind;
    query: { isLoading: boolean; isError: boolean };
  }[] = [
    { kind: "PROJECT", query: projects },
    { kind: "TASK", query: tasks },
    { kind: "OPPORTUNITY", query: opportunities },
    { kind: "EVENT", query: events },
    { kind: "GUILD", query: guilds },
    { kind: "PROPOSAL", query: proposals },
  ];
  const active = lists.filter((list) => wants(list.kind));

  return {
    candidates,
    isLoading:
      active.some((list) => list.query.isLoading) ||
      (wants("PRODUCT") && products.some((query) => query.isLoading)) ||
      (wants("TASK") &&
        (projects.isLoading ||
          unassignedTasks.some((query) => query.isLoading))),
    /** True when any list the member asked for failed, so an empty picker is not read as "you have nothing". */
    hasFailure:
      active.some((list) => list.query.isError) ||
      (wants("PRODUCT") && products.some((query) => query.isError)) ||
      (wants("TASK") &&
        (projects.isError || unassignedTasks.some((query) => query.isError))),
  };
}
