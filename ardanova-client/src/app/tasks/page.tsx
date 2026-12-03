"use client";

import { describeMutationError } from "~/components/ui/query-error-copy";

import { useEffect, useMemo, useState } from "react";
import Link from "next/link";
import { useSession } from "next-auth/react";
import { CheckSquare, Plus, LayoutGrid, List, Zap, Target } from "lucide-react";

import { Button } from "~/components/ui/button";
import { Badge } from "~/components/ui/badge";
import { buildSignInHref } from "~/lib/auth-navigation";
import { Progress } from "~/components/ui/progress";
import { PageFrame } from "~/components/ui/page-frame";
import { PageHeader } from "~/components/ui/page-header";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "~/components/ui/dropdown-menu";
import { FeedListToolbar } from "~/components/feed/feed-list-toolbar";
import {
  FeedListFooter,
  FeedListRegion,
  useRevealMore,
} from "~/components/feed/feed-list-parts";
import { useUrlFilters } from "~/components/feed/use-url-filters";
import { TaskListCard } from "~/components/tasks/task-list-card";
import { feedRoutes } from "~/lib/feed/routes";
import type { TaskRow as CardTaskRow } from "~/lib/feed/list-cards";
import { cn } from "~/lib/utils";
import { api } from "~/trpc/react";
import type { RouterOutputs } from "~/trpc/react";
import { toast } from "sonner";

type ApiTask = RouterOutputs["task"]["getMyTasks"]["items"][number];
type ApiPbi = RouterOutputs["backlog"]["getPbisByProjectId"][number];

type TaskColumnId = "todo" | "in_progress" | "review" | "blocked" | "done";

const taskStatuses: {
  id: TaskColumnId;
  label: string;
  color: string;
  bgColor: string;
}[] = [
  {
    id: "todo",
    label: "To Do",
    color: "text-muted-foreground",
    bgColor: "bg-muted/50",
  },
  {
    id: "in_progress",
    label: "In Progress",
    color: "text-neon",
    bgColor: "bg-neon/10",
  },
  {
    id: "review",
    label: "In Review",
    color: "text-neon-purple",
    bgColor: "bg-neon-purple/10",
  },
  {
    id: "blocked",
    label: "Blocked",
    color: "text-destructive",
    bgColor: "bg-destructive/10",
  },
  {
    id: "done",
    label: "Done",
    color: "text-neon-green",
    bgColor: "bg-neon-green/10",
  },
];

const priorityConfig = {
  urgent: {
    label: "Urgent",
    color: "text-destructive",
    badge: "destructive" as const,
  },
  high: { label: "High", color: "text-neon-pink", badge: "neon-pink" as const },
  medium: { label: "Medium", color: "text-warning", badge: "warning" as const },
  low: {
    label: "Low",
    color: "text-muted-foreground",
    badge: "secondary" as const,
  },
};

function apiStatusToColumn(status: string): TaskColumnId {
  const u = status.toUpperCase();
  if (u === "COMPLETED") return "done";
  if (u === "IN_PROGRESS") return "in_progress";
  if (u === "REVIEW") return "review";
  if (u === "BLOCKED") return "blocked";
  return "todo";
}

function columnToApiStatus(
  col: TaskColumnId,
): "TODO" | "IN_PROGRESS" | "REVIEW" | "COMPLETED" | "BLOCKED" {
  switch (col) {
    case "todo":
      return "TODO";
    case "in_progress":
      return "IN_PROGRESS";
    case "review":
      return "REVIEW";
    case "blocked":
      return "BLOCKED";
    case "done":
      return "COMPLETED";
    default:
      return "TODO";
  }
}

function mapPriority(
  p: string | null | undefined,
): keyof typeof priorityConfig {
  const u = (p ?? "MEDIUM").toUpperCase();
  if (u === "URGENT" || u === "CRITICAL") return "urgent";
  if (u === "HIGH") return "high";
  if (u === "LOW") return "low";
  return "medium";
}

type WorkItemKind = "task" | "pbi";

type TaskRow = {
  id: string;
  kind: WorkItemKind;
  title: string;
  description: string;
  column: TaskColumnId;
  priority: keyof typeof priorityConfig;
  project: { id: string; name: string; color: string };
  assignee: { id: string; name: string; avatar?: string } | null;
  dueDate: Date | null;
  reward: number;
  escrowStatus?: string | null;
  tags: string[];
  /** Only a backlog item carries story points; a task's hour estimate is not converted into one. */
  storyPoints: number | null;
  estimatedHours: number | null;
  createdAt: Date | null;
};

function mapApiTaskToRow(task: ApiTask): TaskRow {
  const ext = task as ApiTask & {
    project?: { id: string; title: string };
    assignedTo?: { id: string; name?: string | null; image?: string | null };
  };
  const project = ext.project
    ? { id: ext.project.id, name: ext.project.title, color: "neon-green" }
    : { id: task.projectId, name: "Project", color: "muted" };

  const assignee = ext.assignedTo
    ? {
        id: String(ext.assignedTo.id),
        name: ext.assignedTo.name ?? "User",
        avatar: ext.assignedTo.image ?? undefined,
      }
    : null;

  const due = task.dueDate;
  const equity = task.equityReward;
  const hours = task.estimatedHours;
  const escrowStatus = task.escrowStatus;

  return {
    id: String(task.id),
    kind: "task",
    title: String(task.title ?? ""),
    description: task.description ?? "",
    column: apiStatusToColumn(String(task.status ?? "TODO")),
    priority: mapPriority(task.priority),
    project: {
      ...project,
      id: String(project.id),
      name: String(project.name),
    },
    assignee,
    dueDate: due ? new Date(due) : null,
    reward: typeof equity === "number" ? Number(equity) : 0,
    escrowStatus,
    tags: task.taskType ? [String(task.taskType)] : [],
    storyPoints: null,
    estimatedHours: typeof hours === "number" && hours > 0 ? hours : null,
    createdAt: task.createdAt ? new Date(task.createdAt) : null,
  };
}

function pbiStatusToColumn(status: string): TaskColumnId | null {
  const u = status.toUpperCase();
  if (u === "DONE") return "done";
  if (u === "IN_PROGRESS") return "in_progress";
  if (u === "CANCELLED") return null; // exclude cancelled
  // NEW and READY both map to todo
  return "todo";
}

function mapPbiToRow(pbi: ApiPbi): TaskRow | null {
  const column = pbiStatusToColumn(String(pbi.status ?? "NEW"));
  if (column === null) return null; // exclude CANCELLED
  return {
    id: String(pbi.id),
    kind: "pbi",
    title: String(pbi.title ?? ""),
    description: pbi.description ?? "",
    column,
    priority: mapPriority(pbi.priority),
    project: {
      id: String(pbi.projectId ?? ""),
      name: "Project",
      color: "neon-yellow",
    },
    assignee: null,
    dueDate: null,
    reward: 0,
    escrowStatus: null,
    tags: pbi.type ? [String(pbi.type)] : [],
    storyPoints: typeof pbi.storyPoints === "number" ? pbi.storyPoints : null,
    estimatedHours: null,
    createdAt: pbi.createdAt ? new Date(pbi.createdAt) : null,
  };
}

const ITEM_OPTIONS = [
  { id: "all", label: "All items" },
  { id: "task", label: "Tasks only" },
  { id: "pbi", label: "Backlog items only" },
] as const;

const TASK_FILTER_DEFAULTS = {
  q: "",
  item: "all",
  project: "all",
  view: "board",
} as const;

const COLUMN_OPTIONS = taskStatuses.map(({ id, label }) => ({ id, label }));

const COLUMN_TO_STATUS: Record<TaskColumnId, string> = {
  todo: "TODO",
  in_progress: "IN_PROGRESS",
  review: "REVIEW",
  blocked: "BLOCKED",
  done: "COMPLETED",
};

/** The page row as the shared task card's row; a backlog item keeps no task page, so its action opens the project board. */
function cardRowOf(task: TaskRow): CardTaskRow {
  return {
    id: task.id,
    title: task.title,
    description: task.description,
    status: COLUMN_TO_STATUS[task.column],
    priority: task.priority,
    taskType: task.tags[0] ?? null,
    assignee: task.assignee
      ? {
          id: task.assignee.id,
          name: task.assignee.name,
          image: task.assignee.avatar,
        }
      : null,
    project: { id: task.project.id, name: task.project.name },
    createdAt: task.createdAt,
    dueDate: task.dueDate,
    kind: task.kind,
  };
}

export default function TasksPage() {
  const { status: sessionStatus } = useSession();

  const { values, set, reset } = useUrlFilters(TASK_FILTER_DEFAULTS);
  const viewMode = values.view === "list" ? "list" : "board";
  const itemFilter = values.item;
  const selectedProject = values.project;
  const searchQuery = values.q;

  const {
    data: tasksData,
    isLoading: tasksLoading,
    error,
    refetch,
  } = api.task.getMyTasks.useQuery(
    { limit: 100 },
    { enabled: sessionStatus === "authenticated" },
  );

  // Collect unique project IDs from user's tasks for PBI fetching
  const projectIds = useMemo(() => {
    const ids = new Set<string>();
    (tasksData?.items ?? []).forEach((t) => {
      if (t.projectId) ids.add(String(t.projectId));
    });
    return Array.from(ids);
  }, [tasksData?.items]);

  // Fetch PBIs for the user's projects using imperative fetch to avoid dynamic hook count
  const [pbiRows, setPbiRows] = useState<TaskRow[]>([]);
  const [pbisLoading, setPbisLoading] = useState(false);
  const [pbiFetchKey, setPbiFetchKey] = useState(0);
  const isLoading = tasksLoading || pbisLoading;

  const utils = api.useUtils();

  useEffect(() => {
    if (projectIds.length === 0) {
      setPbiRows([]);
      return;
    }
    let cancelled = false;
    setPbisLoading(true);
    void Promise.all(
      projectIds.map((pid) =>
        utils.backlog.getPbisByProjectId
          .fetch({ projectId: pid })
          .catch((): ApiPbi[] => []),
      ),
    )
      .then((results) => {
        if (cancelled) return;
        const mapped = results
          .flat()
          .map(mapPbiToRow)
          .filter((r): r is TaskRow => r !== null);
        setPbiRows(mapped);
      })
      .finally(() => {
        if (!cancelled) setPbisLoading(false);
      });
    return () => {
      cancelled = true;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [projectIds, pbiFetchKey]);

  const updateTaskStatus = api.task.updateStatus.useMutation({
    onSuccess: () => {
      void utils.task.getMyTasks.invalidate();
      toast.success("Task updated");
    },
    onError: (e) =>
      toast.error(describeMutationError(e, "update the task status")),
  });

  const updatePbiStatus = api.backlog.updatePbiStatus.useMutation({
    onSuccess: () => {
      setPbiFetchKey((k) => k + 1); // re-trigger PBI fetch
      toast.success("PBI updated");
    },
    onError: (e) =>
      toast.error(describeMutationError(e, "update the PBI status")),
  });

  const taskRows = useMemo(
    () => (tasksData?.items ?? []).map(mapApiTaskToRow),
    [tasksData?.items],
  );
  const rows = useMemo(() => [...taskRows, ...pbiRows], [taskRows, pbiRows]);

  const query = searchQuery.trim().toLowerCase();
  const filteredRows = useMemo(() => {
    return rows.filter((task) => {
      if (itemFilter !== "all" && task.kind !== itemFilter) return false;
      if (selectedProject !== "all" && task.project.id !== selectedProject)
        return false;
      if (query) {
        if (
          !task.title.toLowerCase().includes(query) &&
          !task.description.toLowerCase().includes(query) &&
          !task.project.name.toLowerCase().includes(query)
        ) {
          return false;
        }
      }
      return true;
    });
  }, [rows, selectedProject, query, itemFilter]);

  const tasksByStatus = useMemo(() => {
    const acc = {} as Record<TaskColumnId, TaskRow[]>;
    taskStatuses.forEach((s) => {
      acc[s.id] = filteredRows.filter((t) => t.column === s.id);
    });
    return acc;
  }, [filteredRows]);

  const stats = useMemo(() => {
    const total = filteredRows.length;
    const completed = filteredRows.filter((t) => t.column === "done").length;
    const inProgress = filteredRows.filter(
      (t) => t.column === "in_progress",
    ).length;
    const totalPoints = filteredRows.reduce(
      (sum, t) => sum + (t.storyPoints ?? 0),
      0,
    );
    const completedPoints = filteredRows
      .filter((t) => t.column === "done")
      .reduce((sum, t) => sum + (t.storyPoints ?? 0), 0);
    return { total, completed, inProgress, totalPoints, completedPoints };
  }, [filteredRows]);

  const projects = useMemo(() => {
    const map = new Map<string, { id: string; name: string; color: string }>();
    rows.forEach((t) => map.set(t.project.id, t.project));
    return Array.from(map.values());
  }, [rows]);

  const handleMove = (itemId: string, column: TaskColumnId) => {
    // Determine if this is a PBI or task by checking against known PBI rows
    const item = rows.find((r) => r.id === itemId);
    if (item?.kind === "pbi") {
      // A backlog item has no review or blocked state; moving it there would snap back on reload.
      const pbiStatusMap: Partial<
        Record<TaskColumnId, "NEW" | "IN_PROGRESS" | "DONE">
      > = {
        todo: "NEW",
        in_progress: "IN_PROGRESS",
        done: "DONE",
      };
      const pbiStatus = pbiStatusMap[column];
      if (!pbiStatus) {
        toast.info("Backlog items move between To Do, In Progress and Done.");
        return;
      }
      updatePbiStatus.mutate({ id: itemId, status: pbiStatus });
    } else {
      updateTaskStatus.mutate({
        id: itemId,
        status: columnToApiStatus(column),
      });
    }
  };

  const filterKeys = ["q", "item", "project"] as const;
  const hasFilters =
    query.length > 0 || itemFilter !== "all" || selectedProject !== "all";
  const revealKey = `${query}|${itemFilter}|${selectedProject}`;
  const reveal = useRevealMore(filteredRows, revealKey);

  if (sessionStatus === "loading") {
    return (
      <div className="bg-background flex min-h-screen items-center justify-center">
        <p className="text-muted-foreground">Loading…</p>
      </div>
    );
  }

  if (sessionStatus === "unauthenticated") {
    return (
      <div className="bg-background flex min-h-screen flex-col items-center justify-center gap-4 p-6">
        <p className="text-muted-foreground">Sign in to view your tasks.</p>
        <Button asChild>
          <Link href={buildSignInHref("/tasks")}>Sign in</Link>
        </Button>
      </div>
    );
  }

  const renderCard = (task: TaskRow, density: "compact" | "comfortable") => (
    <TaskListCard
      key={task.id}
      row={cardRowOf(task)}
      density={density}
      reward={task.reward}
      escrowStatus={task.escrowStatus}
      estimatedHours={task.estimatedHours}
      storyPoints={task.storyPoints}
      move={{
        value: task.column,
        options: COLUMN_OPTIONS,
        onMove: (id) => handleMove(task.id, id as TaskColumnId),
      }}
      action={
        task.kind === "pbi" ? (
          <Button asChild size="sm" variant="outline">
            <Link
              href={feedRoutes.projectBoard(task.project.id)}
              data-primary-action=""
            >
              Open board
            </Link>
          </Button>
        ) : undefined
      }
      titleHref={
        task.kind === "pbi"
          ? feedRoutes.projectBoard(task.project.id)
          : undefined
      }
    />
  );

  return (
    <div className="bg-background min-h-screen">
      <PageFrame variant="canvas" className="space-y-0">
        <div className="border-border bg-background relative z-10 border-b-2">
          <div className="p-4">
            <PageHeader
              title="My tasks"
              actions={
                rows.length === 0 && !isLoading && !error ? (
                  // Nothing to choose between yet: go straight to the create flow (it names the missing project).
                  <Button size="sm" className="w-full sm:w-auto" asChild>
                    <Link href="/tasks/create?type=task">
                      <Plus className="mr-2 size-4" />
                      New Item
                    </Link>
                  </Button>
                ) : (
                  <DropdownMenu>
                    <DropdownMenuTrigger asChild>
                      <Button size="sm" className="w-full sm:w-auto">
                        <Plus className="mr-2 size-4" />
                        New Item
                      </Button>
                    </DropdownMenuTrigger>
                    <DropdownMenuContent align="end">
                      <DropdownMenuItem asChild>
                        <Link href="/tasks/create?type=task">
                          <CheckSquare className="mr-2 size-4" />
                          New Task
                        </Link>
                      </DropdownMenuItem>
                      <DropdownMenuItem asChild>
                        <Link href="/tasks/create?type=pbi">
                          <Zap className="mr-2 size-4" />
                          New PBI
                        </Link>
                      </DropdownMenuItem>
                    </DropdownMenuContent>
                  </DropdownMenu>
                )
              }
            />

            <div className="mt-4">
              <FeedListToolbar
                idPrefix="tasks"
                searchLabel="Search tasks"
                query={searchQuery}
                onQueryChange={(value) => set({ q: value }, { replace: true })}
                fields={[
                  {
                    id: "item",
                    label: "Type",
                    value: itemFilter,
                    defaultValue: TASK_FILTER_DEFAULTS.item,
                    options: ITEM_OPTIONS,
                  },
                  {
                    id: "project",
                    label: "Project",
                    value: selectedProject,
                    defaultValue: TASK_FILTER_DEFAULTS.project,
                    options: [
                      { id: "all", label: "All projects" },
                      ...projects.map((project) => ({
                        id: project.id,
                        label: project.name,
                      })),
                    ],
                  },
                ]}
                onFieldChange={(id, value) => set({ [id]: value })}
                onClearAll={() => reset(filterKeys)}
                actions={
                  <div
                    className="border-border flex border-2"
                    role="group"
                    aria-label="Task view"
                  >
                    <Button
                      variant={viewMode === "board" ? "secondary" : "ghost"}
                      size="sm"
                      className="min-h-11"
                      onClick={() => set({ view: "board" })}
                      aria-pressed={viewMode === "board"}
                    >
                      <LayoutGrid className="mr-1 size-4" />
                      Board
                    </Button>
                    <Button
                      variant={viewMode === "list" ? "secondary" : "ghost"}
                      size="sm"
                      className="min-h-11"
                      onClick={() => set({ view: "list" })}
                      aria-pressed={viewMode === "list"}
                    >
                      <List className="mr-1 size-4" />
                      List
                    </Button>
                  </div>
                }
              />
            </div>
          </div>

          <div className="grid grid-cols-1 gap-3 px-4 pb-4 sm:grid-cols-2 lg:flex lg:items-center lg:gap-6">
            {stats.totalPoints > 0 ? (
              <>
                <div className="flex min-w-0 items-center gap-2 text-sm">
                  <Target className="text-muted-foreground size-4" />
                  <span className="text-muted-foreground">
                    Sprint Progress:
                  </span>
                  <span className="text-foreground font-medium">
                    {stats.completedPoints}/{stats.totalPoints} SP
                  </span>
                </div>
                <Progress
                  aria-label="Sprint progress"
                  value={(stats.completedPoints / stats.totalPoints) * 100}
                  variant="neon"
                  className="h-2 w-full lg:max-w-xs lg:flex-1"
                />
              </>
            ) : null}
            <div className="flex flex-wrap items-center gap-x-4 gap-y-2 text-sm sm:col-span-2 lg:col-span-1">
              <span className="text-muted-foreground">
                <span className="text-foreground font-medium">
                  {stats.completed}
                </span>{" "}
                completed
              </span>
              <span className="text-muted-foreground">
                <span className="text-neon font-medium">
                  {stats.inProgress}
                </span>{" "}
                in progress
              </span>
              <span className="text-muted-foreground">
                <span className="text-foreground font-medium">
                  {stats.total - stats.completed - stats.inProgress}
                </span>{" "}
                remaining
              </span>
            </div>
          </div>
        </div>

        <div className="p-4">
          <FeedListRegion
            isPending={isLoading}
            error={error}
            onRetry={() => void refetch()}
            errorTitle="Tasks didn't load."
            count={filteredRows.length}
            filtered={hasFilters}
            empty={{
              title: "No tasks yet",
              action: (
                <Button variant="outline" asChild>
                  <Link href="/tasks/create?type=task">New task</Link>
                </Button>
              ),
            }}
          >
            {viewMode === "board" ? (
              <div className="flex gap-4 overflow-x-auto pb-4">
                {taskStatuses.map((status) => {
                  const tasks = tasksByStatus[status.id] || [];

                  return (
                    <div
                      key={status.id}
                      className="w-[min(20rem,calc(100vw-2rem))] flex-shrink-0"
                    >
                      <div
                        className={cn(
                          "border-border mb-3 flex items-center justify-between border-2 p-3",
                          status.bgColor,
                        )}
                      >
                        <div className="flex items-center gap-2">
                          <span className={cn("font-medium", status.color)}>
                            {status.label}
                          </span>
                          <Badge variant="secondary" size="sm">
                            {tasks.length}
                          </Badge>
                        </div>
                      </div>

                      <div className="flex min-h-[200px] flex-col">
                        {tasks.map((task) => renderCard(task, "compact"))}
                        {tasks.length === 0 && (
                          <div className="border-border text-muted-foreground border-2 border-dashed p-4 text-center text-sm">
                            No tasks
                          </div>
                        )}
                      </div>
                    </div>
                  );
                })}
              </div>
            ) : (
              <>
                <div className="flex flex-col">
                  {reveal.visible.map((task) =>
                    renderCard(task, "comfortable"),
                  )}
                </div>
                <FeedListFooter
                  hasMore={reveal.hasMore}
                  loadedCount={reveal.loadedCount}
                  onLoadMore={reveal.loadMore}
                />
              </>
            )}
          </FeedListRegion>
        </div>
      </PageFrame>
    </div>
  );
}
