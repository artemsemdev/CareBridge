import { keepPreviousData, useInfiniteQuery } from "@tanstack/react-query";
import { taskQueueQueryOptions } from "@/features/coordination/api/tasks";
import type { TaskQueueQuery } from "@/features/coordination/api/tasks";
import { taskStatuses } from "@/features/coordination/tasks/task-queue-search";
import type { TaskBoardColumn } from "@/features/coordination/tasks/TaskBoard";
import type { CareTaskStatus } from "@/shared/api/generated/coordination";
import { toProblemDetails } from "@/shared/states/problem";

/** One column's query: the queue's filters with only its status, paged on its own; it runs only while shown. */
function useColumnQuery(
  query: TaskQueueQuery,
  status: CareTaskStatus,
  shown: boolean,
) {
  return useInfiniteQuery({
    ...taskQueueQueryOptions({ ...query, status: [status] }),
    placeholderData: keepPreviousData,
    enabled: shown,
  });
}

export type TaskColumnQuery = ReturnType<typeof useColumnQuery>;

/**
 * The board's columns (#305): one `GET /v1/tasks?status=<status>` query per status the queue's filter shows, each with
 * its own cursor and "Load more", instead of one page of every status split on the client, where a status whose tasks
 * fall after the first page would show none. The statuses are a fixed list, so there is one hook per status, enabled
 * while its column is on the board (`enabled` false, as in the list layout, runs none).
 */
export function useTaskBoard(query: TaskQueueQuery, enabled: boolean) {
  const statuses: readonly string[] = query.status ?? [];
  const shown = (status: CareTaskStatus) =>
    enabled && statuses.includes(status);
  const queries: Record<CareTaskStatus, TaskColumnQuery> = {
    open: useColumnQuery(query, "open", shown("open")),
    inProgress: useColumnQuery(query, "inProgress", shown("inProgress")),
    deferred: useColumnQuery(query, "deferred", shown("deferred")),
    completed: useColumnQuery(query, "completed", shown("completed")),
    canceled: useColumnQuery(query, "canceled", shown("canceled")),
  };
  const visible = taskStatuses.filter(shown);
  const columns: TaskBoardColumn[] = visible.map((status) => {
    const column = queries[status];
    return {
      status,
      tasks: column.data?.pages.flatMap((page) => page.items) ?? [],
      loading: column.isPending,
      hasMore: column.hasNextPage,
      loadingMore: column.isFetchingNextPage,
      onLoadMore: () => {
        void column.fetchNextPage();
      },
      loadMoreProblem: column.isFetchNextPageError
        ? toProblemDetails(column.error)
        : undefined,
    };
  });
  return { columns, queries: visible.map((status) => queries[status]) };
}
