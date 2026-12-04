import * as z from "zod/mini";
import { activeTaskStatuses } from "@/features/coordination/api/tasks";
import type { TaskQueueQuery } from "@/features/coordination/api/tasks";
import type {
  CareTaskStatus,
  TaskPriority,
  TaskType,
} from "@/shared/api/generated/coordination";

/**
 * The values of each filter, in the order the filters show them. They are the API's enums
 * (`contracts/openapi/coordination.v1.json`); `task-queue-search.test.ts` fails when the API adds or removes one.
 */
export const taskStatuses = [
  "open",
  "inProgress",
  "deferred",
  "completed",
  "canceled",
] as const satisfies readonly CareTaskStatus[];

/** Most urgent first. */
export const taskPriorities = [
  "urgent",
  "high",
  "medium",
  "low",
] as const satisfies readonly TaskPriority[];

export const taskTypes = [
  "alertFollowUp",
  "missedMilestoneFollowUp",
  "manual",
] as const satisfies readonly TaskType[];

export const taskStatusLabels: Record<CareTaskStatus, string> = {
  open: "Open",
  inProgress: "In progress",
  deferred: "Deferred",
  completed: "Completed",
  canceled: "Canceled",
};

export const taskPriorityLabels: Record<TaskPriority, string> = {
  urgent: "Urgent",
  high: "High",
  medium: "Medium",
  low: "Low",
};

export const taskTypeLabels: Record<TaskType, string> = {
  alertFollowUp: "Alert follow-up",
  missedMilestoneFollowUp: "Missed milestone",
  manual: "Manual",
};

/**
 * The queue's views, each a preset of the API's filters:
 *
 * - `mine`: assigned to the user (`assignee=me`), the default;
 * - `dueSoon`: the team's tasks due within the SLA's "due soon" window (4 hours) and not overdue yet;
 * - `overdue`: the team's tasks past their due date;
 * - `unassigned`: the tasks nobody has taken yet;
 * - `team`: every task.
 */
export const taskViews = [
  "mine",
  "dueSoon",
  "overdue",
  "unassigned",
  "team",
] as const;

export type TaskView = (typeof taskViews)[number];

export const taskViewLabels: Record<TaskView, string> = {
  mine: "Assigned to me",
  dueSoon: "Due soon",
  overdue: "Overdue",
  unassigned: "Unassigned",
  team: "Everyone",
};

export const defaultTaskView: TaskView = "mine";

/** How the queue lays out its tasks: columns by status, or a table. */
export const taskLayouts = ["board", "list"] as const;

export type TaskLayout = (typeof taskLayouts)[number];

export const defaultTaskLayout: TaskLayout = "board";

/** The statuses the queue shows without a `status` param: the tasks that still need someone. */
export const defaultTaskStatuses: readonly CareTaskStatus[] =
  activeTaskStatuses;

/** The known values of a comma-separated param, each once, in the filter's order. */
function parseList<Value extends string>(
  values: readonly Value[],
  text: string | undefined,
): Value[] {
  const requested = new Set((text ?? "").split(","));
  return values.filter((value) => requested.has(value));
}

/** A list as a comma-separated param in the filter's order, or `undefined` (left out of the address) when empty. */
function formatList<Value extends string>(
  values: readonly Value[],
  chosen: readonly Value[],
): string | undefined {
  const text = values.filter((value) => chosen.includes(value)).join(",");
  return text === "" ? undefined : text;
}

export function parseTaskStatuses(text: string | undefined): CareTaskStatus[] {
  const statuses = parseList(taskStatuses, text);
  return statuses.length === 0 ? [...defaultTaskStatuses] : statuses;
}

/** The `status` param: left out for the default (open, in progress, deferred) and for none at all. */
export function formatTaskStatuses(
  statuses: readonly CareTaskStatus[],
): string | undefined {
  const text = formatList(taskStatuses, statuses);
  return text === formatList(taskStatuses, defaultTaskStatuses)
    ? undefined
    : text;
}

export const parseTaskPriorities = (text: string | undefined) =>
  parseList(taskPriorities, text);
export const formatTaskPriorities = (values: readonly TaskPriority[]) =>
  formatList(taskPriorities, values);
export const parseTaskTypes = (text: string | undefined) =>
  parseList(taskTypes, text);
export const formatTaskTypes = (values: readonly TaskType[]) =>
  formatList(taskTypes, values);

const guidPattern =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** A comma-separated list param, normalized by `format(parse(value))`; dropped when invalid or empty. */
function listParam(normalize: (value: string) => string | undefined) {
  return z.catch(
    z.optional(z.pipe(z.string(), z.transform(normalize))),
    undefined,
  );
}

/** A GUID param, lower-cased; dropped when it is not one. */
const guidParam = z.catch(
  z.optional(
    z.pipe(
      z.string().check(z.regex(guidPattern)),
      z.transform((value) => value.toLowerCase()),
    ),
  ),
  undefined,
);

/**
 * The search params of `/tasks`, the work queue (#82): a link, a bookmark or a reload shows the same queue, and the
 * open task (`?task=<id>`), so the drawer is a deep link too. An invalid value falls back to the default and the router
 * writes the corrected address back.
 *
 * - `view`: one of `taskViews`; without it, the tasks assigned to the user.
 * - `layout`: `list`; without it, the board.
 * - `status`: comma-separated `CareTaskStatus` values; without it, open, in progress and deferred.
 * - `priority`, `type`: comma-separated values; without them, every value.
 * - `caseId`: one case's tasks. `task`: the task open in the drawer. Both GUIDs, lower-cased.
 *
 * The order is the API's (earliest due first, then most urgent); the pages are not in the address (an opaque cursor).
 */
export const taskQueueSearchSchema = z.object({
  // `mine`, the default, stays out of the address: `?view=mine` falls back to it.
  view: z.catch(
    z.optional(z.enum(["dueSoon", "overdue", "unassigned", "team"])),
    undefined,
  ),
  layout: z.catch(z.optional(z.enum(["list"])), undefined),
  status: listParam((value) => formatTaskStatuses(parseTaskStatuses(value))),
  priority: listParam((value) =>
    formatTaskPriorities(parseTaskPriorities(value)),
  ),
  type: listParam((value) => formatTaskTypes(parseTaskTypes(value))),
  caseId: guidParam,
  task: guidParam,
});

/** The validated search params of `/tasks`, as `useSearch` returns them. */
export type TaskQueueSearch = z.output<typeof taskQueueSearchSchema>;

/** The view the address shows. */
export function taskViewOf(search: TaskQueueSearch): TaskView {
  return search.view ?? defaultTaskView;
}

/** The layout the address shows. */
export function taskLayoutOf(search: TaskQueueSearch): TaskLayout {
  return search.layout ?? defaultTaskLayout;
}

/** The `view` param for a view: none for the default. */
export function toViewParam(view: TaskView): TaskQueueSearch["view"] {
  return view === "mine" ? undefined : view;
}

const viewQueries: Record<TaskView, TaskQueueQuery> = {
  mine: { assignee: "me" },
  dueSoon: { dueSoon: true },
  overdue: { overdue: true },
  unassigned: { unassigned: true },
  team: {},
};

/** The API's query for the address's search params; the filters that are not set are left out. */
export function toTaskQueueQuery(search: TaskQueueSearch): TaskQueueQuery {
  const query: TaskQueueQuery = {
    ...viewQueries[taskViewOf(search)],
    status: parseTaskStatuses(search.status),
  };
  const priority = parseTaskPriorities(search.priority);
  if (priority.length > 0) {
    query.priority = priority;
  }
  const type = parseTaskTypes(search.type);
  if (type.length > 0) {
    query.type = type;
  }
  if (search.caseId !== undefined) {
    query.caseId = search.caseId;
  }
  return query;
}

/** The filters "Clear filters" removes; the view, the layout and the open task stay. */
export const noTaskFilters = {
  status: undefined,
  priority: undefined,
  type: undefined,
  caseId: undefined,
} as const satisfies Partial<Record<keyof TaskQueueSearch, undefined>>;

/** True when a filter narrows the view. */
export function hasTaskFilters(search: TaskQueueSearch): boolean {
  return (Object.keys(noTaskFilters) as (keyof typeof noTaskFilters)[]).some(
    (key) => search[key] !== undefined,
  );
}
