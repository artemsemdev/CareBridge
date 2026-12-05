import { keepPreviousData, useInfiniteQuery } from "@tanstack/react-query";
import { getRouteApi } from "@tanstack/react-router";
import { taskQueueQueryOptions } from "@/features/coordination/api/tasks";
import type { TaskAction } from "@/features/coordination/api/tasks";
import {
  hasTaskFilters,
  noTaskFilters,
  taskLayoutOf,
  taskViewLabels,
  taskViewOf,
  toTaskQueueQuery,
} from "@/features/coordination/tasks/task-queue-search";
import type { TaskQueueSearch } from "@/features/coordination/tasks/task-queue-search";
import type { TaskAbilities } from "@/features/coordination/tasks/task-actions";
import { TaskBoard } from "@/features/coordination/tasks/TaskBoard";
import { TaskDrawer } from "@/features/coordination/tasks/TaskDrawer";
import { TaskFilters } from "@/features/coordination/tasks/TaskFilters";
import { TaskNoticeAlert } from "@/features/coordination/tasks/TaskNoticeAlert";
import {
  TaskLayoutSwitch,
  TaskQueueEmpty,
  TaskQueueFooter,
  TaskViewNav,
} from "@/features/coordination/tasks/TaskQueueParts";
import { TaskTable } from "@/features/coordination/tasks/TaskTable";
import { useTaskBoard } from "@/features/coordination/tasks/use-task-board";
import { useTaskActions } from "@/features/coordination/tasks/use-task-actions";
import type { TaskResponse } from "@/shared/api/generated/coordination";
import { hasPermission } from "@/shared/auth/permissions";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";

const route = getRouteApi("/tasks");

/**
 * The work queue (`/tasks`, #82): the Coordination API's tasks, earliest due first, for `coordination.read`.
 *
 * - **Views** (`?view=`): assigned to me (the default), due soon, overdue, unassigned and everyone; **filters** for
 *   status, priority, type and case; all in the address (`task-queue-search.ts`).
 * - **Board or list** (`?layout=list`): columns by status (`TaskBoard`), or a table (`TaskTable`). The board reads each
 *   column on its own (`useTaskBoard`: one query per status, #305) with a "Load more" per column; the list reads the
 *   whole queue in one query with one "Load more". Both follow the API's cursor.
 * - **Changes**: start, complete and reopen from a card or a row; every action, assignment included, in the drawer
 *   (`?task=<id>`, `TaskDrawer`). With `coordination.write` (Cora) the lifecycle actions, with `coordination.assign`
 *   (Cora, Omar) the assignment; a read-only role (Dr. Lee) sees the same queue without them. Every change sends the
 *   task's ETag; a `412` or `409` reads the queue again and says so.
 * - **Freshness**: each live push (#81) refreshes the queue, and every 30 seconds without the live connection.
 */
export function TaskQueuePage() {
  const search = route.useSearch();
  const navigate = route.useNavigate();
  const user = route.useRouteContext({ select: ({ user }) => user });
  const abilities: TaskAbilities = {
    canWrite: hasPermission(user, "coordination.write"),
    canAssign: hasPermission(user, "coordination.assign"),
    subject: user.sub,
  };
  const view = taskViewOf(search);
  const layout = taskLayoutOf(search);
  const queueQuery = toTaskQueueQuery(search);
  const list = useInfiniteQuery({
    ...taskQueueQueryOptions(queueQuery),
    placeholderData: keepPreviousData,
    enabled: layout === "list",
  });
  const board = useTaskBoard(queueQuery, layout === "board");
  // The queries on screen: the list's one, or one per column of the board.
  const queries = layout === "list" ? [list] : board.queries;
  const failed = queries.find(
    (query) => query.isError && !query.isFetchNextPageError,
  );
  const tasks = queries.flatMap(
    (query) => query.data?.pages.flatMap((page) => page.items) ?? [],
  );
  // Nothing to show yet. A board column read after the others (a status added to the filter) says so in its place.
  const pending =
    tasks.length === 0 && queries.some((query) => query.isPending);
  const actions = useTaskActions();
  const knownAssignees = [
    ...new Set(
      tasks.flatMap((task) =>
        task.assigneeId === null ? [] : [task.assigneeId],
      ),
    ),
  ];

  function changeSearch(change: Partial<TaskQueueSearch>) {
    void navigate({ search: (previous) => ({ ...previous, ...change }) });
  }

  const shared = {
    search,
    abilities,
    pending: actions.pending,
    busy: queries.some((query) => query.isPlaceholderData),
    onAction: (task: TaskResponse, action: TaskAction) => {
      void actions.act(task, action);
    },
    onAssignToMe: (task: TaskResponse) => {
      void actions.assign(task, abilities.subject);
    },
  };

  return (
    <div className="mx-auto flex w-full max-w-7xl flex-col gap-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div className="flex flex-col gap-1">
          <h1 className="text-3xl font-semibold tracking-tight">Tasks</h1>
          <p className="text-muted-foreground">
            {taskViewLabels[view]}: the care team&apos;s follow-up work,
            earliest due first. The view and filters are part of the address.
          </p>
        </div>
        <TaskLayoutSwitch
          search={search}
          onLayoutChange={(next) => {
            changeSearch({ layout: next === "list" ? "list" : undefined });
          }}
        />
      </header>

      <TaskViewNav search={search} />
      <TaskFilters search={search} onSearchChange={changeSearch} />
      {actions.notice !== undefined && search.task === undefined && (
        <TaskNoticeAlert
          notice={actions.notice}
          onDismiss={actions.dismissNotice}
        />
      )}

      {pending ? (
        <LoadingSkeleton variant="cards" rows={3} label="Loading tasks…" />
      ) : failed !== undefined ? (
        <ProblemDetailsAlert
          problem={toProblemDetails(failed.error)}
          action={
            <Button
              variant="outline"
              size="sm"
              onClick={() => {
                for (const query of queries) {
                  if (query.isError) {
                    void query.refetch();
                  }
                }
              }}
            >
              Try again
            </Button>
          }
        />
      ) : tasks.length === 0 ? (
        <TaskQueueEmpty
          view={view}
          filtered={hasTaskFilters(search)}
          onClearFilters={() => {
            changeSearch(noTaskFilters);
          }}
        />
      ) : (
        <div className="flex flex-col gap-4">
          {layout === "board" ? (
            <>
              <TaskBoard columns={board.columns} {...shared} />
              <TaskQueueFooter
                count={tasks.length}
                hasMore={board.columns.some((column) => column.hasMore)}
              />
            </>
          ) : (
            <>
              <TaskTable tasks={tasks} {...shared} />
              <TaskQueueFooter
                count={tasks.length}
                hasMore={list.hasNextPage}
                loading={list.isFetchingNextPage}
                onLoadMore={() => {
                  void list.fetchNextPage();
                }}
              />
              {list.isFetchNextPageError && (
                <ProblemDetailsAlert problem={toProblemDetails(list.error)} />
              )}
            </>
          )}
        </div>
      )}

      <TaskDrawer
        taskId={search.task}
        abilities={abilities}
        knownAssignees={knownAssignees}
        onClose={() => {
          changeSearch({ task: undefined });
        }}
      />
    </div>
  );
}
