"use client";

import { useMemo, type ReactNode } from "react";
import { CalendarDays, Clock, Coins, Gauge } from "lucide-react";

import { FeedCard } from "~/components/feed/feed-card";
import type { FeedCardDensity } from "~/components/feed/feed-item-card";
import { Fact, FactsRow } from "~/components/feed/bodies/body-parts";
import { TaskEconomicState } from "~/components/tasks/task-economic-state";
import { feedRoutes } from "~/lib/feed/routes";
import { taskCard, type TaskRow } from "~/lib/feed/list-cards";
import { cn, daysUntilDateOnly, formatDateOnly } from "~/lib/utils";

export interface TaskMove {
  /** The task's current column or status id. */
  value: string;
  options: ReadonlyArray<{ id: string; label: string }>;
  onMove: (id: string) => void;
}

export interface TaskListCardProps {
  row: TaskRow;
  /** `compact` inside a board column or rail; `comfortable` in a list. */
  density?: FeedCardDensity;
  /** Units the task awards, and its escrow state. */
  reward?: number;
  escrowStatus?: string | null;
  estimatedHours?: number | null;
  /** A backlog item's points. */
  storyPoints?: number | null;
  /** The status control; a quiet select beside the one primary action. */
  move?: TaskMove;
  /** Replaces "Open task" (a backlog item opens its project board). */
  action?: ReactNode;
  titleHref?: string;
}

function dueLabel(dueDate: Date, done: boolean): string {
  const days = daysUntilDateOnly(dueDate);
  // A finished task is never overdue or due soon: it keeps its date.
  if (days === null || done) return formatDateOnly(dueDate);
  if (days < -1) return `${Math.abs(days)}d overdue`;
  if (days === -1) return "1d overdue";
  if (days === 0) return "Due today";
  if (days === 1) return "Due tomorrow";
  if (days < 7) return `${days}d left`;
  return formatDateOnly(dueDate);
}

/** One task as the shared feed card; every task list (page, board column, project tab) renders this and nothing else. */
export function TaskListCard({
  row,
  density,
  reward = 0,
  escrowStatus,
  estimatedHours,
  storyPoints,
  move,
  action,
  titleHref,
}: TaskListCardProps) {
  const card = useMemo(() => taskCard(row), [row]);
  const due = row.dueDate ? new Date(row.dueDate) : null;
  const done = card.state?.code === "COMPLETED";
  const overdue = due !== null && !done && (daysUntilDateOnly(due) ?? 0) < 0;
  const hasFacts =
    due !== null ||
    reward > 0 ||
    Boolean(estimatedHours) ||
    storyPoints != null;
  const projectSlug = row.project?.slug || row.project?.id;
  return (
    <FeedCard
      card={card}
      density={density}
      listing={{
        authorHref: row.assignee
          ? undefined
          : projectSlug
            ? feedRoutes.project(projectSlug)
            : null,
        action,
        titleHref,
        secondary: move ? (
          <label className="flex items-center">
            <span className="sr-only">{`Move ${row.title}`}</span>
            <select
              value={move.value}
              onChange={(event) => move.onMove(event.target.value)}
              className="bg-card border-border text-foreground focus-visible:outline-ring min-h-11 cursor-pointer border-2 px-2 py-1 text-sm focus-visible:outline-2"
            >
              {move.options.map((option) => (
                <option key={option.id} value={option.id}>
                  {option.label}
                </option>
              ))}
            </select>
          </label>
        ) : undefined,
        extra: hasFacts ? (
          <FactsRow>
            {due ? (
              <Fact icon={<CalendarDays />}>
                <span className={cn(overdue && "text-destructive")}>
                  {dueLabel(due, done)}
                </span>
              </Fact>
            ) : null}
            {estimatedHours ? (
              <Fact icon={<Clock />}>{estimatedHours}h estimate</Fact>
            ) : null}
            {storyPoints != null ? (
              <Fact icon={<Gauge />}>{storyPoints} points</Fact>
            ) : null}
            {reward > 0 ? (
              <Fact icon={<Coins />}>
                {reward} units
                <TaskEconomicState
                  allocationUnits={reward}
                  escrowStatus={escrowStatus}
                />
              </Fact>
            ) : null}
          </FactsRow>
        ) : undefined,
      }}
    />
  );
}
