import { Link } from "@tanstack/react-router";
import { cn } from "cn";
import {
  ClipboardCheckIcon,
  KanbanIcon,
  ListIcon,
  SearchXIcon,
} from "lucide-react";
import {
  taskLayoutOf,
  taskViewLabels,
  taskViewOf,
  taskViews,
  toViewParam,
} from "@/features/coordination/tasks/task-queue-search";
import type {
  TaskLayout,
  TaskQueueSearch,
  TaskView,
} from "@/features/coordination/tasks/task-queue-search";
import { EmptyState } from "@/shared/states/EmptyState";
import { Button } from "@/shared/ui/button";

/**
 * The queue's views as links in a navigation landmark: each is an address (`?view=overdue`), so the back button, a
 * bookmark or a new tab work, and the current one is `aria-current="page"`. Switching keeps the filters and the layout
 * and closes the drawer.
 */
export function TaskViewNav({ search }: { search: TaskQueueSearch }) {
  const current = taskViewOf(search);
  return (
    <nav aria-label="Task views">
      <ul className="flex flex-wrap gap-1 border-b">
        {taskViews.map((view) => {
          const active = view === current;
          return (
            <li key={view}>
              <Link
                to="/tasks"
                search={{ ...search, view: toViewParam(view), task: undefined }}
                aria-current={active ? "page" : undefined}
                className={cn(
                  "-mb-px inline-flex border-b-2 px-3 py-2 text-sm font-medium outline-none focus-visible:ring-2 focus-visible:ring-ring",
                  active
                    ? "border-primary text-foreground"
                    : "border-transparent text-muted-foreground hover:text-foreground",
                )}
              >
                {taskViewLabels[view]}
              </Link>
            </li>
          );
        })}
      </ul>
    </nav>
  );
}

const layouts: { value: TaskLayout; label: string; icon: typeof ListIcon }[] = [
  { value: "board", label: "Board", icon: KanbanIcon },
  { value: "list", label: "List", icon: ListIcon },
];

/** Board or list, as toggle buttons in a labelled group; the choice is the address's `layout`. */
export function TaskLayoutSwitch({
  search,
  onLayoutChange,
}: {
  search: TaskQueueSearch;
  onLayoutChange: (layout: TaskLayout) => void;
}) {
  const current = taskLayoutOf(search);
  return (
    <div role="group" aria-label="Layout" className="flex gap-1">
      {layouts.map(({ value, label, icon: Icon }) => (
        <Button
          key={value}
          size="sm"
          variant={value === current ? "default" : "outline"}
          aria-pressed={value === current}
          onClick={() => {
            onLayoutChange(value);
          }}
        >
          <Icon aria-hidden="true" />
          {label}
        </Button>
      ))}
    </div>
  );
}

const emptyTexts: Record<TaskView, { title: string; description: string }> = {
  mine: {
    title: "Nothing assigned to you",
    description:
      "Tasks you start or are assigned appear here. Unassigned tasks wait in the Unassigned view.",
  },
  dueSoon: {
    title: "Nothing due in the next 4 hours",
    description: "Tasks whose SLA ends within 4 hours appear here.",
  },
  overdue: {
    title: "No overdue tasks",
    description: "Every open task is within its SLA.",
  },
  unassigned: {
    title: "No unassigned tasks",
    description:
      "Tasks created from alerts wait here until someone takes them.",
  },
  team: {
    title: "No tasks",
    description: "Tasks are created from alerts and by coordinators.",
  },
};

/** The queue with no tasks: the view is empty, or the filters match nothing. */
export function TaskQueueEmpty({
  view,
  filtered,
  onClearFilters,
}: {
  view: TaskView;
  filtered: boolean;
  onClearFilters: () => void;
}) {
  if (filtered) {
    return (
      <EmptyState
        icon={SearchXIcon}
        title="No tasks match these filters"
        description="Change or clear the filters to see more tasks."
        action={
          <Button variant="outline" onClick={onClearFilters}>
            Clear filters
          </Button>
        }
      />
    );
  }
  return <EmptyState icon={ClipboardCheckIcon} {...emptyTexts[view]} />;
}

/**
 * Below the tasks: how many are shown, politely announced when it changes, and "Load more" while the API has more. The
 * board leaves `onLoadMore` out: each of its columns has its own "Load more".
 */
export function TaskQueueFooter({
  count,
  hasMore,
  loading = false,
  onLoadMore,
}: {
  count: number;
  hasMore: boolean;
  loading?: boolean;
  onLoadMore?: () => void;
}) {
  return (
    <div className="flex flex-wrap items-center justify-between gap-4">
      <p
        role="status"
        aria-live="polite"
        className="text-sm text-muted-foreground"
      >
        {!hasMore
          ? `Showing all ${String(count)} ${count === 1 ? "task" : "tasks"}.`
          : onLoadMore === undefined
            ? `Showing ${String(count)} tasks. A column whose count ends in "+" has more.`
            : `Showing the first ${String(count)} tasks.`}
      </p>
      {hasMore && onLoadMore !== undefined && (
        <Button variant="outline" disabled={loading} onClick={onLoadMore}>
          {loading ? "Loading more…" : "Load more"}
        </Button>
      )}
    </div>
  );
}
