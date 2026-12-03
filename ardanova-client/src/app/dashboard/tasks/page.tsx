"use client";

import { useEffect, useMemo, useState } from "react";
import Link from "next/link";
import { useSession } from "next-auth/react";
import { LayoutGrid, List, Plus, FolderKanban } from "lucide-react";

import { Button } from "~/components/ui/button";
import { PageFrame } from "~/components/ui/page-frame";
import { PageHeader } from "~/components/ui/page-header";
import { FeedListToolbar } from "~/components/feed/feed-list-toolbar";
import {
  FeedListFooter,
  FeedListRegion,
  useRevealMore,
} from "~/components/feed/feed-list-parts";
import { useUrlFilters } from "~/components/feed/use-url-filters";
import { TaskListCard } from "~/components/tasks/task-list-card";
import type { TaskRow as CardTaskRow } from "~/lib/feed/list-cards";
import { cn, isDateOnlyPast } from "~/lib/utils";
import { buildSignInHref } from "~/lib/auth-navigation";
import { handleTabListKeyDown } from "~/lib/accessibility";
import { api } from "~/trpc/react";
import type { RouterOutputs } from "~/trpc/react";

// ─── Types ────────────────────────────────────────────────────────────────────

type ApiTask = RouterOutputs["task"]["getMyTasks"]["items"][number];
type AllApiTask = RouterOutputs["task"]["getAll"]["items"][number];

type TaskStatus = "TODO" | "IN_PROGRESS" | "REVIEW" | "COMPLETED" | "BLOCKED";
type TaskPriority = "LOW" | "MEDIUM" | "HIGH" | "URGENT";
type TaskType =
  | "FEATURE"
  | "BUG"
  | "ENHANCEMENT"
  | "DOCUMENTATION"
  | "RESEARCH"
  | "DESIGN"
  | "TESTING"
  | "REVIEW"
  | "MAINTENANCE"
  | "OTHER";

type NormalizedTask = {
  id: string;
  title: string;
  description: string;
  status: TaskStatus;
  priority: TaskPriority;
  type: TaskType | null;
  project: { id: string; name: string };
  assignee: { id: string; name: string; avatar?: string } | null;
  dueDate: Date | null;
  equityReward: number;
  estimatedHours: number | null;
  createdAt: Date | null;
  escrowStatus: string | null;
};

// ─── Helpers ──────────────────────────────────────────────────────────────────

function normalizeStatus(raw: string | null | undefined): TaskStatus {
  const u = (raw ?? "TODO").toUpperCase();
  if (u === "IN_PROGRESS") return "IN_PROGRESS";
  if (u === "REVIEW") return "REVIEW";
  if (u === "COMPLETED" || u === "DONE") return "COMPLETED";
  if (u === "BLOCKED") return "BLOCKED";
  return "TODO";
}

function normalizePriority(raw: string | null | undefined): TaskPriority {
  const u = (raw ?? "MEDIUM").toUpperCase();
  if (u === "LOW") return "LOW";
  if (u === "HIGH") return "HIGH";
  if (u === "URGENT" || u === "CRITICAL") return "URGENT";
  return "MEDIUM";
}

function normalizeType(raw: string | null | undefined): TaskType | null {
  if (!raw) return null;
  const u = raw.toUpperCase() as TaskType;
  const valid: TaskType[] = [
    "FEATURE",
    "BUG",
    "ENHANCEMENT",
    "DOCUMENTATION",
    "RESEARCH",
    "DESIGN",
    "TESTING",
    "REVIEW",
    "MAINTENANCE",
    "OTHER",
  ];
  return valid.includes(u) ? u : null;
}

function mapMyTask(task: ApiTask): NormalizedTask {
  const ext = task as ApiTask & {
    project?: { id: string; title: string };
    assignedTo?: { id: string; name?: string | null; image?: string | null };
    dueDate?: string | null;
    equityReward?: number | null;
    estimatedHours?: number | null;
  };

  return {
    id: String(task.id),
    title: String(task.title ?? ""),
    description: String(task.description ?? ""),
    status: normalizeStatus(String(task.status ?? "TODO")),
    priority: normalizePriority(task.priority),
    type: normalizeType(task.taskType),
    project: ext.project
      ? { id: String(ext.project.id), name: String(ext.project.title) }
      : { id: String(task.projectId), name: "Project" },
    assignee: ext.assignedTo
      ? {
          id: String(ext.assignedTo.id),
          name: String(ext.assignedTo.name ?? "User"),
          avatar: ext.assignedTo.image ?? undefined,
        }
      : null,
    dueDate: ext.dueDate ? new Date(ext.dueDate) : null,
    equityReward: typeof ext.equityReward === "number" ? ext.equityReward : 0,
    estimatedHours:
      typeof ext.estimatedHours === "number" ? ext.estimatedHours : null,
    createdAt: task.createdAt ? new Date(task.createdAt) : null,
    escrowStatus: task.escrowStatus ?? null,
  };
}

function mapAllTask(task: AllApiTask): NormalizedTask {
  return mapMyTask(task);
}

// ─── Stat card ────────────────────────────────────────────────────────────────

function StatCard({
  label,
  value,
  accent,
}: {
  label: string;
  value: number;
  accent?: string;
}) {
  return (
    <div className="bg-card border-border flex min-w-[110px] items-center border-2 p-3">
      <div>
        <p
          className={cn(
            "font-mono text-xl leading-none font-bold",
            accent ?? "text-foreground",
          )}
        >
          {value}
        </p>
        <p className="text-muted-foreground mt-0.5 font-mono text-[10px] tracking-widest uppercase">
          {label}
        </p>
      </div>
    </div>
  );
}

// ─── Main page ────────────────────────────────────────────────────────────────

type ActiveTab = "mine" | "all";
type ViewMode = "list" | "grid";
type SortBy = "dueDate" | "priority" | "status" | "createdAt";

const TASK_FILTER_DEFAULTS = {
  tab: "mine",
  q: "",
  status: "ALL",
  priority: "ALL",
  type: "ALL",
  sort: "dueDate",
  view: "list",
} as const;

const toOptions = (entries: ReadonlyArray<readonly [string, string]>) =>
  entries.map(([id, label]) => ({ id, label }));

const STATUS_OPTIONS = toOptions([
  ["ALL", "All statuses"],
  ["TODO", "To do"],
  ["IN_PROGRESS", "In progress"],
  ["REVIEW", "In review"],
  ["COMPLETED", "Completed"],
  ["BLOCKED", "Blocked"],
]);
const PRIORITY_OPTIONS = toOptions([
  ["ALL", "All priorities"],
  ["LOW", "Low"],
  ["MEDIUM", "Medium"],
  ["HIGH", "High"],
  ["URGENT", "Urgent"],
]);
const TYPE_OPTIONS = toOptions([
  ["ALL", "All types"],
  ["FEATURE", "Feature"],
  ["BUG", "Bug"],
  ["ENHANCEMENT", "Enhancement"],
  ["DOCUMENTATION", "Documentation"],
  ["RESEARCH", "Research"],
  ["DESIGN", "Design"],
  ["TESTING", "Testing"],
  ["REVIEW", "Review"],
  ["MAINTENANCE", "Maintenance"],
  ["OTHER", "Other"],
]);
const SORT_OPTIONS = toOptions([
  ["dueDate", "Due date"],
  ["priority", "Priority"],
  ["status", "Status"],
  ["createdAt", "Newest"],
]);

const FILTER_KEYS = ["q", "status", "priority", "type"] as const;

/** The normalized row as the shared task card's row. */
function cardRowOf(task: NormalizedTask): CardTaskRow {
  return {
    id: task.id,
    title: task.title,
    description: task.description,
    status: task.status,
    priority: task.priority,
    taskType: task.type,
    assignee: task.assignee
      ? {
          id: task.assignee.id,
          name: task.assignee.name,
          image: task.assignee.avatar,
        }
      : null,
    project: task.project,
    createdAt: task.createdAt,
    dueDate: task.dueDate,
  };
}

const PRIORITY_RANK: Record<TaskPriority, number> = {
  URGENT: 0,
  HIGH: 1,
  MEDIUM: 2,
  LOW: 3,
};
const STATUS_RANK: Record<TaskStatus, number> = {
  BLOCKED: 0,
  IN_PROGRESS: 1,
  REVIEW: 2,
  TODO: 3,
  COMPLETED: 4,
};

export default function DashboardTasksPage() {
  const { status: sessionStatus } = useSession();

  const { values, set, reset } = useUrlFilters(TASK_FILTER_DEFAULTS);
  const activeTab: ActiveTab = values.tab === "all" ? "all" : "mine";
  const viewMode: ViewMode = values.view === "grid" ? "grid" : "list";
  const search = values.q;
  const statusFilter = values.status as TaskStatus | "ALL";
  const priorityFilter = values.priority as TaskPriority | "ALL";
  const typeFilter = values.type as TaskType | "ALL";
  const sortBy = values.sort as SortBy;

  // Debounce search
  const [debouncedSearch, setDebouncedSearch] = useState(search.trim());
  useEffect(() => {
    const t = setTimeout(() => setDebouncedSearch(search.trim()), 300);
    return () => clearTimeout(t);
  }, [search]);

  // ── Queries ──────────────────────────────────────────────────────────────────

  const {
    data: myTasksData,
    isLoading: myLoading,
    error: myError,
    refetch: refetchMine,
  } = api.task.getMyTasks.useQuery(
    { limit: 50 },
    { enabled: sessionStatus === "authenticated" },
  );

  const {
    data: allTasksData,
    isLoading: allLoading,
    error: allError,
    refetch: refetchAll,
  } = api.task.getAll.useQuery(
    {
      limit: 50,
      search: debouncedSearch || undefined,
      status: statusFilter !== "ALL" ? statusFilter : undefined,
      priority: priorityFilter !== "ALL" ? priorityFilter : undefined,
      type: typeFilter !== "ALL" ? typeFilter : undefined,
    },
    { enabled: sessionStatus === "authenticated" && activeTab === "all" },
  );

  // ── Normalize ─────────────────────────────────────────────────────────────────

  const myTasks = useMemo(
    () => (myTasksData?.items ?? []).map(mapMyTask),
    [myTasksData],
  );

  const allTasks = useMemo(
    () => (allTasksData?.items ?? []).map(mapAllTask),
    [allTasksData],
  );

  // ── Active data set ───────────────────────────────────────────────────────────

  const rawTasks = useMemo(() => {
    if (activeTab === "mine") return myTasks;
    return allTasks;
  }, [activeTab, myTasks, allTasks]);

  const isLoading = activeTab === "mine" ? myLoading : allLoading;
  const activeError = activeTab === "mine" ? myError : allError;
  const refetchActive = activeTab === "mine" ? refetchMine : refetchAll;

  // ── Client-side filter for assigned tasks ─────────────────────────────────────

  const filtered = useMemo(() => {
    // For "all" tab, filtering is server-side; only sort client-side.
    let rows =
      activeTab === "all"
        ? rawTasks
        : rawTasks.filter((t) => {
            if (statusFilter !== "ALL" && t.status !== statusFilter)
              return false;
            if (priorityFilter !== "ALL" && t.priority !== priorityFilter)
              return false;
            if (typeFilter !== "ALL" && t.type !== typeFilter) return false;
            if (debouncedSearch) {
              const q = debouncedSearch.toLowerCase();
              if (
                !t.title.toLowerCase().includes(q) &&
                !t.project.name.toLowerCase().includes(q)
              )
                return false;
            }
            return true;
          });

    // Sort
    rows = [...rows].sort((a, b) => {
      switch (sortBy) {
        case "priority":
          return PRIORITY_RANK[a.priority] - PRIORITY_RANK[b.priority];
        case "status":
          return STATUS_RANK[a.status] - STATUS_RANK[b.status];
        case "dueDate": {
          if (!a.dueDate && !b.dueDate) return 0;
          if (!a.dueDate) return 1;
          if (!b.dueDate) return -1;
          return a.dueDate.getTime() - b.dueDate.getTime();
        }
        case "createdAt":
          return (b.createdAt?.getTime() ?? 0) - (a.createdAt?.getTime() ?? 0);
        default:
          return 0;
      }
    });

    return rows;
  }, [
    rawTasks,
    activeTab,
    statusFilter,
    priorityFilter,
    typeFilter,
    debouncedSearch,
    sortBy,
  ]);

  // ── Stats ─────────────────────────────────────────────────────────────────────

  const stats = useMemo(() => {
    const base = myTasks; // stats always from "my tasks"
    const now = new Date();
    const weekAgo = new Date(now.getTime() - 7 * 86400000);
    return {
      total: base.length,
      inProgress: base.filter((t) => t.status === "IN_PROGRESS").length,
      blocked: base.filter((t) => t.status === "BLOCKED").length,
      completedThisWeek: base.filter(
        (t) =>
          t.status === "COMPLETED" &&
          t.dueDate &&
          !isDateOnlyPast(t.dueDate, weekAgo),
      ).length,
    };
  }, [myTasks]);

  // ── Tab config ────────────────────────────────────────────────────────────────

  const tabs: { id: ActiveTab; label: string }[] = [
    { id: "mine", label: "My Tasks" },
    { id: "all", label: "Workspace Tasks" },
  ];

  // ── Auth guard ────────────────────────────────────────────────────────────────

  const hasFilters =
    search.trim() !== "" ||
    statusFilter !== "ALL" ||
    priorityFilter !== "ALL" ||
    typeFilter !== "ALL";
  const reveal = useRevealMore(
    filtered,
    `${activeTab}|${debouncedSearch}|${statusFilter}|${priorityFilter}|${typeFilter}|${sortBy}`,
  );

  if (sessionStatus === "loading") {
    return (
      <div className="flex min-h-[60vh] items-center justify-center">
        <p className="text-muted-foreground font-mono text-sm">Loading…</p>
      </div>
    );
  }

  if (sessionStatus === "unauthenticated") {
    return (
      <div className="flex min-h-[60vh] flex-col items-center justify-center gap-4">
        <p className="text-muted-foreground">Sign in to view your tasks.</p>
        <Button asChild>
          <Link href={buildSignInHref("/dashboard/tasks")}>Sign in</Link>
        </Button>
      </div>
    );
  }

  // ── Render ────────────────────────────────────────────────────────────────────

  return (
    <div className="bg-background min-h-screen">
      <PageFrame variant="canvas" className="space-y-0">
        {/* ── Sticky header ── */}
        <div className="border-border bg-background relative z-10 border-b-2">
          <div className="p-4 pb-0">
            <PageHeader
              title="Tasks"
              actions={
                <Button asChild size="sm">
                  <Link href="/tasks/create">
                    <Plus className="mr-2 size-4" />
                    New Task
                  </Link>
                </Button>
              }
            />

            {/* Tabs */}
            <div
              className="flex gap-0 overflow-x-auto border-b-0"
              role="tablist"
              aria-label="Task scope"
              onKeyDown={handleTabListKeyDown}
            >
              {tabs.map((tab) => (
                <button
                  key={tab.id}
                  type="button"
                  onClick={() => set({ tab: tab.id })}
                  role="tab"
                  id={`dashboard-tasks-tab-${tab.id}`}
                  aria-selected={activeTab === tab.id}
                  aria-controls={`dashboard-tasks-panel-${tab.id}`}
                  tabIndex={activeTab === tab.id ? 0 : -1}
                  className={cn(
                    "min-h-11 border-b-2 px-4 py-2 font-mono text-sm whitespace-nowrap transition-colors",
                    activeTab === tab.id
                      ? "text-primary border-primary"
                      : "text-muted-foreground hover:text-foreground hover:border-border border-transparent",
                  )}
                >
                  {tab.label}
                </button>
              ))}
            </div>
          </div>

          <div className="px-4 pt-3">
            <FeedListToolbar
              idPrefix="dashboard-tasks"
              searchLabel="Search tasks"
              query={search}
              onQueryChange={(value) => set({ q: value }, { replace: true })}
              fields={[
                {
                  id: "status",
                  label: "Status",
                  value: statusFilter,
                  defaultValue: TASK_FILTER_DEFAULTS.status,
                  options: STATUS_OPTIONS,
                },
                {
                  id: "priority",
                  label: "Priority",
                  value: priorityFilter,
                  defaultValue: TASK_FILTER_DEFAULTS.priority,
                  options: PRIORITY_OPTIONS,
                },
                {
                  id: "type",
                  label: "Type",
                  value: typeFilter,
                  defaultValue: TASK_FILTER_DEFAULTS.type,
                  options: TYPE_OPTIONS,
                },
                {
                  id: "sort",
                  label: "Sort by",
                  value: sortBy,
                  defaultValue: TASK_FILTER_DEFAULTS.sort,
                  options: SORT_OPTIONS,
                },
              ]}
              onFieldChange={(id, value) => set({ [id]: value })}
              onClearAll={() => reset(FILTER_KEYS)}
              actions={
                <div
                  className="border-border flex border-2"
                  role="group"
                  aria-label="Task view"
                >
                  <Button
                    type="button"
                    variant={viewMode === "list" ? "secondary" : "ghost"}
                    size="icon"
                    className="min-h-11 min-w-11"
                    onClick={() => set({ view: "list" })}
                    aria-label="List view"
                    aria-pressed={viewMode === "list"}
                  >
                    <List />
                  </Button>
                  <Button
                    type="button"
                    variant={viewMode === "grid" ? "secondary" : "ghost"}
                    size="icon"
                    className="min-h-11 min-w-11"
                    onClick={() => set({ view: "grid" })}
                    aria-label="Grid view"
                    aria-pressed={viewMode === "grid"}
                  >
                    <LayoutGrid />
                  </Button>
                </div>
              }
            />
          </div>
        </div>

        {/* ── Stats bar ── */}
        {!activeError && (
          <div className="border-border bg-background/80 flex flex-wrap gap-3 border-b-2 px-4 py-3">
            <StatCard label="Total" value={stats.total} />
            <StatCard
              label="In Progress"
              value={stats.inProgress}
              accent="text-neon"
            />
            <StatCard
              label="Blocked"
              value={stats.blocked}
              accent="text-destructive"
            />
            <StatCard
              label="Done This Week"
              value={stats.completedThisWeek}
              accent="text-neon-green"
            />
            <div className="text-muted-foreground ml-auto flex items-center gap-2 self-center font-mono text-xs">
              <FolderKanban className="size-3.5" />
              <span>
                Showing{" "}
                <span className="text-foreground font-semibold">
                  {filtered.length}
                </span>{" "}
                tasks
              </span>
            </div>
          </div>
        )}

        {/* ── Content ── */}
        <div
          className="p-4"
          role="tabpanel"
          id={`dashboard-tasks-panel-${activeTab}`}
          aria-labelledby={`dashboard-tasks-tab-${activeTab}`}
        >
          <FeedListRegion
            isPending={isLoading}
            error={activeError}
            onRetry={() => void refetchActive()}
            errorTitle="Tasks didn't load."
            count={filtered.length}
            filtered={hasFilters}
            empty={{
              title: "No tasks yet",
              action: (
                <Button asChild variant="outline">
                  <Link href="/tasks/create">New task</Link>
                </Button>
              ),
            }}
          >
            <div
              className={cn(
                viewMode === "grid"
                  ? "grid grid-cols-1 gap-x-4 sm:grid-cols-2 lg:grid-cols-3"
                  : "flex flex-col",
              )}
            >
              {reveal.visible.map((task) => (
                <TaskListCard
                  key={task.id}
                  row={cardRowOf(task)}
                  density={viewMode === "grid" ? "compact" : "comfortable"}
                  reward={task.equityReward}
                  escrowStatus={task.escrowStatus}
                  estimatedHours={task.estimatedHours}
                />
              ))}
            </div>
            <FeedListFooter
              hasMore={reveal.hasMore}
              loadedCount={reveal.loadedCount}
              onLoadMore={reveal.loadMore}
            />
          </FeedListRegion>
        </div>
      </PageFrame>
    </div>
  );
}
