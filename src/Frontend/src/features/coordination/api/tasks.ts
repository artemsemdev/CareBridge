import {
  infiniteQueryOptions,
  mutationOptions,
  queryOptions,
} from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import {
  createQueryKeys,
  isApiError,
  unwrap,
  unwrapVersioned,
} from "@/shared/api";
import type { Versioned } from "@/shared/api";
import { coordinationApi } from "@/shared/api/generated/coordination";
import type {
  CareTaskStatus,
  CreateTaskRequest,
  TaskResponse,
  operations,
} from "@/shared/api/generated/coordination";
import { liveRefetchInterval } from "@/shared/live";

/** The filters of a task list as the API takes them (`GET /v1/tasks`, without the paging), and as its query key holds them (#82). */
export type TaskListParams = Omit<
  NonNullable<operations["ListTasks"]["parameters"]["query"]>,
  "cursor" | "pageSize"
>;

/**
 * The work queue's query (#82): the API's filters, except that "due soon" is a flag rather than a `dueBefore` time,
 * so the query key stays the same while the clock moves. The request computes `dueBefore` from the time it is sent.
 */
export type TaskQueueQuery = Omit<TaskListParams, "dueBefore"> & {
  /** Only the tasks due within `dueSoonWindowMs` that are not overdue yet. */
  dueSoon?: boolean;
};

/**
 * The query keys of the care tasks: `["coordination", "tasks", ...]`. The work queue's lists are `list(query)`, one
 * task `detail(id)`, a case's tasks `forCase(caseId)`, the counters `summary(assignee)`. Every change of a task
 * invalidates `all`.
 */
export const taskKeys = {
  ...createQueryKeys<TaskQueueQuery>("coordination", "tasks"),
  forCase: (caseId: string) =>
    ["coordination", "tasks", "case", caseId] as const,
  summary: (assignee: string) =>
    ["coordination", "tasks", "summary", assignee] as const,
};

/**
 * Marks every task query stale and refetches the ones on screen. For other features and the live updates hook (#81),
 * which must not reach into `taskKeys`.
 */
export function invalidateTasks(queryClient: QueryClient): Promise<void> {
  return queryClient.invalidateQueries({ queryKey: taskKeys.all });
}

/**
 * Like `invalidateTasks`, but leaves the user's own counters (`summary("me")`, the sidebar's) alone: for a new task,
 * which the API always creates unassigned (assigning is its own change, with its own push), so it cannot change them.
 */
export function invalidateNewTask(queryClient: QueryClient): Promise<void> {
  const ownSummary = taskKeys.summary("me");
  return queryClient.invalidateQueries({
    queryKey: taskKeys.all,
    predicate: ({ queryKey }) =>
      !(queryKey[2] === ownSummary[2] && queryKey[3] === ownSummary[3]),
  });
}

/** Tasks per page of the queue. The API allows 1 to 100 and defaults to 25. */
export const taskPageSize = 25;

/** How often the queue and the counter poll without a live connection; with one, pushes refresh them (#81). */
export const taskRefreshInterval = 30_000;

/** The API's "due soon" window (`Coordination:Tasks:DueSoonWindow`, 4 hours by default), as `tasks:summarize` counts it. */
export const dueSoonWindowMs = 4 * 60 * 60 * 1000;

/** The statuses of a task that still needs someone: the queue's default, the board's columns. */
export const activeTaskStatuses = [
  "open",
  "inProgress",
  "deferred",
] as const satisfies readonly CareTaskStatus[];

/** The API's query for the work queue's query at `now`. */
export function toTaskListQuery(
  { dueSoon, ...query }: TaskQueueQuery,
  now: number,
): TaskListParams {
  return dueSoon === true
    ? {
        ...query,
        overdue: false,
        dueBefore: new Date(now + dueSoonWindowMs).toISOString(),
      }
    : query;
}

/**
 * The work queue, one page per API call (`GET /v1/tasks`): earliest due first, then most urgent (the API's order), with
 * a keyset cursor, so "Load more" appends the next page. It refreshes on each live push (#81), and every 30 seconds
 * without the live connection.
 */
export function taskQueueQueryOptions(query: TaskQueueQuery) {
  return infiniteQueryOptions({
    queryKey: taskKeys.list(query),
    queryFn: ({ pageParam, signal }) =>
      unwrap(
        coordinationApi.GET("/v1/tasks", {
          params: {
            query: {
              ...toTaskListQuery(query, Date.now()),
              pageSize: taskPageSize,
              ...(pageParam === undefined ? {} : { cursor: pageParam }),
            },
          },
          signal,
        }),
      ),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (lastPage) =>
      lastPage.hasMore && lastPage.nextCursor !== null
        ? lastPage.nextCursor
        : undefined,
    refetchInterval: liveRefetchInterval(taskRefreshInterval),
  });
}

/** The most tasks a case's tab shows: the first page of 50, earliest due first. */
export const caseTasksLimit = 50;

/** The tasks of one case that still need someone (`GET /v1/tasks?caseId=&status=open&status=inProgress&status=deferred`). */
export function caseTasksQueryOptions(caseId: string) {
  return queryOptions({
    queryKey: taskKeys.forCase(caseId),
    queryFn: ({ signal }) =>
      unwrap(
        coordinationApi.GET("/v1/tasks", {
          params: {
            query: {
              caseId,
              status: [...activeTaskStatuses],
              pageSize: caseTasksLimit,
            },
          },
          signal,
        }),
      ),
  });
}

/** One task with its ETag (`GET /v1/tasks/{id}`): the drawer, whose actions send the ETag back in `If-Match`. */
export function taskQueryOptions(id: string) {
  return queryOptions({
    queryKey: taskKeys.detail(id),
    queryFn: ({ signal }) =>
      unwrapVersioned(
        coordinationApi.GET("/v1/tasks/{id}", {
          params: { path: { id } },
          signal,
        }),
      ),
  });
}

/**
 * The counters of the tasks assigned to `assignee` (`GET /v1/tasks:summarize?assignee=me`): the sidebar shows them, so
 * they refresh on each push, every 30 seconds without the live connection and when the window regains focus.
 */
export function taskSummaryQueryOptions(assignee = "me") {
  return queryOptions({
    queryKey: taskKeys.summary(assignee),
    queryFn: ({ signal }) =>
      unwrap(
        coordinationApi.GET("/v1/tasks:summarize", {
          params: { query: { assignee } },
          signal,
        }),
      ),
    staleTime: 10_000,
    refetchInterval: liveRefetchInterval(taskRefreshInterval),
    refetchOnWindowFocus: true,
  });
}

/** The lifecycle actions of a task (AIP-136 custom methods, `coordination.write`). */
export type TaskAction = "start" | "complete" | "defer" | "reopen" | "cancel";

/** A change of one task, over the version the user saw (its `etag`). */
export interface TaskChange {
  id: string;
  etag: string;
}

export interface TaskTransitionVariables extends TaskChange {
  action: TaskAction;
}

export interface AssignTaskVariables extends TaskChange {
  /** The subject of the user who gets the task. */
  assigneeId: string;
}

/** `true` for the API's `412`: the task changed since it was read, so the change was not made. */
export function isStaleTaskError(error: unknown): boolean {
  return isApiError(error) && error.status === 412;
}

function taskPath({ id, etag }: TaskChange) {
  return { path: { id }, header: { "If-Match": etag } };
}

function transition({ action, ...change }: TaskTransitionVariables) {
  const params = taskPath(change);
  switch (action) {
    case "start":
      return coordinationApi.POST("/v1/tasks/{id}:start", { params });
    case "complete":
      return coordinationApi.POST("/v1/tasks/{id}:complete", { params });
    case "defer":
      return coordinationApi.POST("/v1/tasks/{id}:defer", { params });
    case "reopen":
      return coordinationApi.POST("/v1/tasks/{id}:reopen", { params });
    case "cancel":
      return coordinationApi.POST("/v1/tasks/{id}:cancel", { params });
  }
}

/**
 * What a task change does to the cache: on success the API's answer (the task and its new ETag) replaces the cached
 * task at once; whatever happened (done, `412` stale, `409`, `403`) every task query is read again, and the change
 * stays pending until then, so the queue and the drawer show the task as it is now.
 */
function refreshTasks(queryClient: QueryClient) {
  return {
    onSuccess: (changed: Versioned<TaskResponse>) => {
      queryClient.setQueryData(taskKeys.detail(changed.data.id), changed);
    },
    onSettled: () => queryClient.invalidateQueries({ queryKey: taskKeys.all }),
  };
}

/** Starts, completes, defers, reopens or cancels a task (`POST /v1/tasks/{id}:<action>`, `If-Match`). */
export function taskTransitionMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...taskKeys.all, "transition"],
    mutationFn: (variables: TaskTransitionVariables) =>
      unwrapVersioned(transition(variables)),
    ...refreshTasks(queryClient),
  });
}

/** Assigns or reassigns a task (`POST /v1/tasks/{id}:assign`, `coordination.assign`, `If-Match`). */
export function assignTaskMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...taskKeys.all, "assign"],
    mutationFn: ({ assigneeId, ...change }: AssignTaskVariables) =>
      unwrapVersioned(
        coordinationApi.POST("/v1/tasks/{id}:assign", {
          params: taskPath(change),
          body: { assigneeId },
        }),
      ),
    ...refreshTasks(queryClient),
  });
}

export interface CreateTaskVariables {
  request: CreateTaskRequest;
  idempotencyKey: string;
}

/** Creates a manual task for a case (`POST /v1/tasks`, `coordination.write`, `Idempotency-Key`). */
export function createTaskMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...taskKeys.all, "create"],
    mutationFn: ({ request, idempotencyKey }: CreateTaskVariables) =>
      unwrapVersioned(
        coordinationApi.POST("/v1/tasks", {
          params: { header: { "Idempotency-Key": idempotencyKey } },
          body: request,
        }),
      ),
    ...refreshTasks(queryClient),
  });
}
