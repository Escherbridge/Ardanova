"use client";

import { describeMutationError } from "~/components/ui/query-error-copy";

import { useState, useMemo } from "react";
import Link from "next/link";
import { Plus, Loader2, LayoutGrid, List } from "lucide-react";
import { Button } from "~/components/ui/button";
import { Badge } from "~/components/ui/badge";
import { FeedListToolbar } from "~/components/feed/feed-list-toolbar";
import {
  FeedListFooter,
  FeedListRegion,
  useRevealMore,
} from "~/components/feed/feed-list-parts";
import { useUrlFilters } from "~/components/feed/use-url-filters";
import { TaskListCard } from "~/components/tasks/task-list-card";
import type { TaskRow as CardTaskRow } from "~/lib/feed/list-cards";
import { api, type RouterInputs, type RouterOutputs } from "~/trpc/react";
import { toast } from "sonner";

interface TasksTabProps {
  projectId: string;
  isOwner: boolean;
  /** Names the project on a card with no assignee. */
  projectName?: string;
  projectSlug?: string;
}

const KANBAN_COLUMNS = [
  "TODO",
  "IN_PROGRESS",
  "REVIEW",
  "COMPLETED",
  "BLOCKED",
] as const;
type TaskStatus = RouterInputs["task"]["updateStatus"]["status"];
type TaskPriority = NonNullable<RouterInputs["task"]["create"]["priority"]>;
type TaskType = RouterInputs["task"]["create"]["type"];
type ProjectTask = RouterOutputs["task"]["getAll"]["items"][number];

type TaskAssignee = {
  name?: string | null;
  image?: string | null;
};

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

function getTaskAssignee(task: ProjectTask): TaskAssignee | null {
  if (!isRecord(task)) return null;
  const value = task.assignedTo;
  if (!isRecord(value)) return null;

  return {
    name: typeof value.name === "string" ? value.name : null,
    image: typeof value.image === "string" ? value.image : null,
  };
}

function isTaskStatus(value: string): value is TaskStatus {
  return KANBAN_COLUMNS.some((status) => status === value);
}

const statusVariant: Record<
  TaskStatus,
  "outline" | "neon" | "neon-purple" | "neon-green" | "destructive"
> = {
  TODO: "outline",
  IN_PROGRESS: "neon",
  REVIEW: "neon-purple",
  COMPLETED: "neon-green",
  BLOCKED: "destructive",
};

const statusLabel: Record<TaskStatus, string> = {
  TODO: "To do",
  IN_PROGRESS: "In progress",
  REVIEW: "In review",
  COMPLETED: "Completed",
  BLOCKED: "Blocked",
};

const STATUS_MOVE_OPTIONS = KANBAN_COLUMNS.map((id) => ({
  id,
  label: statusLabel[id],
}));

const priorityOptions = [
  "LOW",
  "MEDIUM",
  "HIGH",
  "URGENT",
] as const satisfies readonly TaskPriority[];
const typeOptions = [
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
] as const satisfies readonly TaskType[];

function isTaskPriority(value: string): value is TaskPriority {
  return priorityOptions.some((priority) => priority === value);
}

function isTaskType(value: string): value is TaskType {
  return typeOptions.some((type) => type === value);
}

function getTaskStatusLabel(status: string): string {
  return isTaskStatus(status) ? statusLabel[status] : status;
}

const TASK_FILTER_DEFAULTS = {
  tq: "",
  tstatus: "all",
  tpriority: "all",
  ttype: "all",
  tview: "board",
} as const;
const FILTER_KEYS = ["tq", "tstatus", "tpriority", "ttype"] as const;

const allOr = (
  all: string,
  ids: readonly string[],
  label: (id: string) => string,
) => [
  { id: "all", label: all },
  ...ids.map((id) => ({ id, label: label(id) })),
];
const sentence = (code: string) =>
  code
    .toLowerCase()
    .replace(/_/g, " ")
    .replace(/^./, (c) => c.toUpperCase());

const STATUS_FILTER_OPTIONS = allOr(
  "All statuses",
  KANBAN_COLUMNS,
  getTaskStatusLabel,
);
const PRIORITY_FILTER_OPTIONS = allOr(
  "All priorities",
  priorityOptions,
  sentence,
);
const TYPE_FILTER_OPTIONS = allOr("All types", typeOptions, sentence);

export default function TasksTab({
  projectId,
  isOwner,
  projectName,
  projectSlug,
}: TasksTabProps) {
  const { values, set, reset } = useUrlFilters(TASK_FILTER_DEFAULTS);
  const viewMode = values.tview === "list" ? "list" : "board";
  const searchText = values.tq;
  const filterStatus = values.tstatus;
  const filterPriority = values.tpriority;
  const filterType = values.ttype;

  const utils = api.useUtils();
  const {
    data: tasks,
    isLoading,
    error,
    refetch,
  } = api.task.getAll.useQuery({ projectId, limit: 100 });

  const updateStatusMutation = api.task.updateStatus.useMutation({
    onSuccess: () => {
      toast.success("Status updated");
      void utils.task.getAll.invalidate();
    },
    onError: (err) => {
      toast.error(describeMutationError(err, "update the status"));
    },
  });
  const moveTask = (id: string, status: string) => {
    if (isTaskStatus(status)) updateStatusMutation.mutate({ id, status });
  };

  const filteredTasks = useMemo(() => {
    const needle = searchText.trim().toLowerCase();
    return (tasks?.items ?? []).filter((task) => {
      if (needle && !task.title?.toLowerCase().includes(needle)) return false;
      if (filterStatus !== "all" && task.status !== filterStatus) return false;
      if (filterPriority !== "all" && task.priority !== filterPriority)
        return false;
      if (filterType !== "all" && task.taskType !== filterType) return false;
      return true;
    });
  }, [tasks, searchText, filterStatus, filterPriority, filterType]);

  const tasksByStatus = useMemo(() => {
    const grouped: Record<TaskStatus, ProjectTask[]> = {
      TODO: [],
      IN_PROGRESS: [],
      REVIEW: [],
      COMPLETED: [],
      BLOCKED: [],
    };
    for (const task of filteredTasks) {
      if (isTaskStatus(task.status)) {
        grouped[task.status].push(task);
      } else {
        grouped.TODO.push(task);
      }
    }
    return grouped;
  }, [filteredTasks]);

  const hasFilters =
    searchText.trim() !== "" ||
    filterStatus !== "all" ||
    filterPriority !== "all" ||
    filterType !== "all";
  const reveal = useRevealMore(
    filteredTasks,
    `${searchText}|${filterStatus}|${filterPriority}|${filterType}`,
  );

  const renderCard = (
    task: ProjectTask,
    density: "compact" | "comfortable",
  ) => (
    <TaskListCard
      key={task.id}
      row={cardRowOf(task, projectId, projectName, projectSlug)}
      density={density}
      reward={Number(task.equityReward ?? 0)}
      escrowStatus={task.escrowStatus}
      estimatedHours={task.estimatedHours}
      move={{
        value: isTaskStatus(task.status) ? task.status : "TODO",
        options: STATUS_MOVE_OPTIONS,
        onMove: (status) => moveTask(task.id, status),
      }}
    />
  );

  return (
    <div className="space-y-4">
      <FeedListToolbar
        idPrefix="project-tasks"
        searchLabel="Search project tasks"
        query={searchText}
        onQueryChange={(value) => set({ tq: value }, { replace: true })}
        fields={[
          {
            id: "tstatus",
            label: "Status",
            value: filterStatus,
            defaultValue: TASK_FILTER_DEFAULTS.tstatus,
            options: STATUS_FILTER_OPTIONS,
          },
          {
            id: "tpriority",
            label: "Priority",
            value: filterPriority,
            defaultValue: TASK_FILTER_DEFAULTS.tpriority,
            options: PRIORITY_FILTER_OPTIONS,
          },
          {
            id: "ttype",
            label: "Type",
            value: filterType,
            defaultValue: TASK_FILTER_DEFAULTS.ttype,
            options: TYPE_FILTER_OPTIONS,
          },
        ]}
        onFieldChange={(id, value) => set({ [id]: value })}
        onClearAll={() => reset(FILTER_KEYS)}
        actions={
          <>
            <div
              className="border-border flex border-2"
              role="group"
              aria-label="Task view"
            >
              <Button
                type="button"
                variant={viewMode === "board" ? "secondary" : "ghost"}
                size="icon"
                className="min-h-11 min-w-11"
                onClick={() => set({ tview: "board" })}
                aria-label="Board view"
                aria-pressed={viewMode === "board"}
              >
                <LayoutGrid className="size-4" aria-hidden="true" />
              </Button>
              <Button
                type="button"
                variant={viewMode === "list" ? "secondary" : "ghost"}
                size="icon"
                className="min-h-11 min-w-11"
                onClick={() => set({ tview: "list" })}
                aria-label="List view"
                aria-pressed={viewMode === "list"}
              >
                <List className="size-4" aria-hidden="true" />
              </Button>
            </div>
            {isOwner ? (
              <Button variant="neon" size="sm" asChild className="min-h-11">
                <Link href={`/tasks/create?projectId=${projectId}`}>
                  <Plus className="mr-1 size-4" aria-hidden="true" />
                  Create task
                </Link>
              </Button>
            ) : null}
          </>
        }
      />

      <FeedListRegion
        isPending={isLoading}
        error={error}
        onRetry={() => void refetch()}
        errorTitle="Tasks didn't load."
        count={viewMode === "board" && !hasFilters ? 1 : filteredTasks.length}
        filtered={hasFilters}
        empty={{ title: "No tasks yet" }}
      >
        {viewMode === "board" ? (
          <div className="flex max-w-full gap-4 overflow-x-auto overscroll-x-contain pb-4">
            {KANBAN_COLUMNS.map((column) => (
              <KanbanColumn
                key={column}
                status={column}
                tasks={tasksByStatus[column] ?? []}
                projectId={projectId}
                isOwner={isOwner}
                renderCard={(task) => renderCard(task, "compact")}
              />
            ))}
          </div>
        ) : (
          <>
            <div className="flex flex-col">
              {reveal.visible.map((task) => renderCard(task, "comfortable"))}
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
  );
}

/** The API task as the shared task card's row. */
function cardRowOf(
  task: ProjectTask,
  projectId: string,
  projectName?: string,
  projectSlug?: string,
): CardTaskRow {
  const assignee = getTaskAssignee(task);
  const assigneeId =
    isRecord(task.assignedTo) && typeof task.assignedTo.id === "string"
      ? task.assignedTo.id
      : (task.assignedToId ?? undefined);
  return {
    id: task.id,
    title: task.title,
    description: task.description,
    status: task.status,
    priority: task.priority,
    taskType: task.taskType,
    assignee:
      assignee && assigneeId
        ? { id: assigneeId, name: assignee.name, image: assignee.image }
        : null,
    project: projectName
      ? { id: projectId, name: projectName, slug: projectSlug }
      : null,
    createdAt: task.createdAt,
    dueDate: task.dueDate,
  };
}

/* ─── Kanban Column ─── */
function KanbanColumn({
  status,
  tasks,
  projectId,
  isOwner,
  renderCard,
}: {
  status: TaskStatus;
  tasks: ProjectTask[];
  projectId: string;
  isOwner: boolean;
  renderCard: (task: ProjectTask) => React.ReactNode;
}) {
  const [showQuickAdd, setShowQuickAdd] = useState(false);
  const [quickTitle, setQuickTitle] = useState("");
  const [quickPriority, setQuickPriority] = useState<TaskPriority>("MEDIUM");

  const utils = api.useUtils();
  const createMutation = api.task.create.useMutation();
  const moveMutation = api.task.updateStatus.useMutation();
  const quickAddPending = createMutation.isPending || moveMutation.isPending;

  const handleQuickAdd = async () => {
    if (!quickTitle.trim() || quickAddPending) return;
    try {
      const createdTask = await createMutation.mutateAsync({
        projectId,
        title: quickTitle.trim(),
        priority: quickPriority,
        type: "FEATURE",
      });

      setQuickTitle("");
      setShowQuickAdd(false);

      if (status !== "TODO") {
        try {
          await moveMutation.mutateAsync({ id: createdTask.id, status });
          toast.success(`Task created in ${statusLabel[status]}`);
        } catch (moveError) {
          const message =
            moveError instanceof Error ? moveError.message : "Unknown error";
          toast.error(
            `Task was created in TODO, but could not be moved to ${statusLabel[status]}: ${message}`,
          );
        }
      } else {
        toast.success("Task created in TODO");
      }
    } catch (createError) {
      const message =
        createError instanceof Error ? createError.message : "Unknown error";
      toast.error(`Task was not created: ${message}`);
    } finally {
      await utils.task.getAll.invalidate({ projectId });
    }
  };

  return (
    <div className="w-[280px] flex-shrink-0">
      {/* Column header */}
      <div className="mb-3 flex items-center justify-between px-1">
        <div className="flex items-center gap-2">
          <span className="text-muted-foreground font-mono text-xs tracking-widest uppercase">
            {statusLabel[status]}
          </span>
          <Badge variant={statusVariant[status]} size="sm">
            {tasks.length}
          </Badge>
        </div>
      </div>

      {/* Cards */}
      <div className="flex min-h-[100px] flex-col">
        {tasks.map((task) => renderCard(task))}
      </div>

      {/* Quick-add */}
      {isOwner && (
        <div className="mt-2">
          {showQuickAdd ? (
            <div className="bg-card border-border space-y-2 border-2 p-3">
              <input
                aria-label={`New task title in ${getTaskStatusLabel(status)}`}
                type="text"
                placeholder="Task title..."
                value={quickTitle}
                onChange={(e) => setQuickTitle(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === "Enter" && !e.nativeEvent.isComposing) {
                    e.preventDefault();
                    void handleQuickAdd();
                  }
                  if (e.key === "Escape") setShowQuickAdd(false);
                }}
                className="border-border focus:border-primary min-h-11 w-full border-2 bg-transparent px-3 py-2 text-sm focus:outline-none"
                autoFocus
              />
              <div className="flex items-center gap-2">
                <select
                  aria-label={`Priority for new task in ${getTaskStatusLabel(status)}`}
                  value={quickPriority}
                  onChange={(e) => {
                    if (isTaskPriority(e.target.value)) {
                      setQuickPriority(e.target.value);
                    }
                  }}
                  className="bg-card border-border focus:border-primary min-h-11 flex-1 border-2 px-2 py-1 text-xs focus:outline-none"
                >
                  {priorityOptions.map((p) => (
                    <option key={p} value={p}>
                      {p}
                    </option>
                  ))}
                </select>
                <Button
                  size="sm"
                  variant="neon"
                  onClick={() => void handleQuickAdd()}
                  disabled={quickAddPending || !quickTitle.trim()}
                  className="min-h-11 font-mono text-xs"
                >
                  {quickAddPending ? (
                    <Loader2 className="size-3 animate-spin" />
                  ) : (
                    "ADD"
                  )}
                </Button>
                <Button
                  size="sm"
                  variant="ghost"
                  onClick={() => setShowQuickAdd(false)}
                  className="min-h-11 text-xs"
                >
                  Cancel
                </Button>
              </div>
            </div>
          ) : (
            <button
              onClick={() => setShowQuickAdd(true)}
              className="text-muted-foreground hover:text-foreground border-border hover:border-primary flex min-h-11 w-full items-center gap-1 border-2 border-dashed px-3 py-2 text-xs transition-colors"
            >
              <Plus className="size-3" />
              Quick add
            </button>
          )}
        </div>
      )}
    </div>
  );
}
