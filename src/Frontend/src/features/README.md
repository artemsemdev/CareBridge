# Features

One folder per bounded context, named after the context in kebab-case: `care-management`, `monitoring`,
`coordination`, `notifications`, `audit`, `insights` ([ADR-014](../../../../docs/decisions/014-right-sized-service-decomposition.md)).
A feature folder holds everything its screens need: components, hooks, forms and schemas, its API calls, and the tests
next to the files they test (`*.test.ts(x)`).

```text
src/features/
└── care-management/
    ├── cases/          One folder per screen or resource: its page, components, search schema and tests
    ├── components/     Components shared by several screens of the feature
    ├── hooks/
    ├── api/            Query keys, queryOptions and mutationOptions (see "Calling the API")
    ├── testing/        Test-only code: MSW handlers and synthetic data factories (see src/test/msw/handlers.ts)
    └── index.ts        The feature's public surface
```

Rules:

- A feature imports from `@/shared/...` and from other features only through their `index.ts`.
- `@/shared/...` never imports from a feature.
- Code moves to `src/shared` only when a second feature needs it.
- `src/routes` imports a page from the page's own module (`@/features/care-management/cases/CaseListPage`), never
  through `index.ts`: the router's code splitting moves only what the route file imports directly into the route's
  chunk, so a page exported from `index.ts` would land in the main bundle. `index.ts` exports what the route options
  need before the page loads: search schemas and their defaults, `queryOptions` for loaders.
- For the same reason, a component that one feature mounts inside another feature's page is imported from its own
  module too: the case page (care-management) imports monitoring's `ObservationsTab` from
  `@/features/monitoring/observations/ObservationsTab`, so it stays in the case page's chunk. A build showed it in the
  main bundle when `index.ts` exported it, because the case page's search schema imports the tab's time ranges from
  that `index.ts`.
- No feature component over ~200 lines (#67): ESLint's `max-lines` fails a `.tsx` file in `src/features` over 220
  lines of code (blank lines and comments do not count; tests and stories are left out). A big screen is a module per
  section, each with small components, as the case page is.

`care-management` holds, on the Care Management API:

- the case list and the intake form (`cases/`, `intake/`, #66);
- the case page (`case-detail/`, #67): the header and the tabs, the open tab in the address (`?tab=care-plan`). Each
  tab is a module of its own: `overview/` (key dates, plan progress, and the status changes of #210), `care-plan/`
  (milestones, complete and skip). The Observations and Alerts tabs are monitoring's, the Tasks and Appointments tabs
  coordination's, the Timeline tab insights' and the Audit tab audit's (below).
- the status changes (`overview/CaseStatusActions.tsx`, #210), for `cases.write`: put on hold (with a reason), resume,
  close (with an outcome) and mark readmitted (confirmed), each that needs input in its own dialog. The buttons follow
  the case state machine, one table in `overview/case-actions.ts` that a test checks against the context's README.

`cases/CaseListPage.tsx`, `intake/NewCaseSheet.tsx` and `api/cases.ts` are the worked examples of a list, a form and
the API calls; `api/care-plan.ts` and `care-plan/CarePlanTab.tsx` of a change under optimistic concurrency, and
`api/case-transitions.ts` of one that changes another resource too (closing a case cancels its plan).

`monitoring` holds, on the Monitoring API (#74):

- the Observations tab of the case page (`observations/ObservationsTab.tsx`), for `observations.read`: one trend chart
  per observation type with readings (`VitalsChart`), drawn on the type's threshold bands with abnormal readings
  marked by severity, its text summary and its table (`ReadingsTable`, TanStack Table), and the time range (48 hours,
  7 days, 30 days) in the address (`?tab=observations&range=48h`). The charts are a small custom SVG
  ([README, "Charts"](../../README.md#charts)); their geometry is `observations/chart-geometry.ts`.
- the record-observation form (`record/`), for `observations.record`: React Hook Form with the Zod schema of
  `record/record-observation-schema.ts`, the unit and plausible range from the catalog, an `Idempotency-Key` per
  submission, the API's field errors on the form, and a notice when the new reading is abnormal.
- the grading of a reading against its bands (`components/grading.ts`), the rules engine's rule as the context's README
  states it, over the bands that `GET /v1/observation-types` returns: the screen keeps no copy of a limit.
- `api/observations.ts` (the case's readings over a window, following the cursor; recording a reading) and
  `api/observation-types.ts` (the catalog).

- the alert queue (`alerts/AlertQueuePage.tsx`, `/alerts`, #75), for `alerts.read`: the API's alerts in triage order
  (TanStack Table, "Load more" on the cursor), with the filters in the address (`alerts/alert-queue-search.ts`; open
  and acknowledged by default). With `alerts.triage`: acknowledge, resolve with a note (`ResolveAlertDialog`, 1 to
  1000 characters), and acknowledge a selection in one batch, with each alert's outcome reported
  (`alerts/batch-outcome.ts`). Every action sends the alert's ETag; a `412` or `409` reads the queue again and says so
  (`alerts/use-alert-triage.ts`).
- the queue's keyboard shortcuts: one table (`alerts/queue-shortcuts.ts`) that the `?` dialog lists and the handler
  (`alerts/queue-keyboard.ts`) runs, a roving focus on the rows (`AlertTable`), and no shortcut while typing in a
  field or in a dialog.
- the SLA countdown of an open critical alert (`alerts/EscalationStatus.tsx`), from the API's `escalationDueAt`: a
  `timer` whose changes are never announced, and one polite announcement on the page when an alert on screen crosses
  into escalation.
- the sidebar's Alerts counter (`components/alert-nav-count.ts`, from `GET /v1/alerts:summarize`): the open alerts,
  the critical ones shown first; it refreshes on each live push (#81), every 30 seconds without a live connection, on window focus, and after triage or a recorded
  reading.
- the case's alerts (`alerts/CaseAlertsPanel.tsx`, #74), for `alerts.read`, at the top of the Observations tab's side
  column (`ObservationsTab`'s `alertsPanel`), linking to the queue filtered to the case. After a reading is recorded
  in the tab it polls every 2 seconds for 30 seconds, so an alert the rules raise shows without a reload.
- the case page's Alerts tab (`alerts/CaseAlertsTab.tsx`, #305), listed with `alerts.read`: the same panel, then a
  link to the case's resolved alerts in the queue (`/alerts?caseId=&status=resolved`); triage happens in the queue.
- `api/alerts.ts`: the queue (infinite), a case's alerts, the counters and the triage mutations; every mutation, and
  recording a reading, invalidates `alertKeys.all`. `invalidateAlerts(queryClient)` does the same for code outside
  the feature (the live updates, #81). The queue and the counters poll every 30 seconds without a live connection and
  every 5 minutes with one (`liveRefetchInterval`, [README, "Live updates"](../../README.md#live-updates)).
- `api/own-observations.ts`: the readings this tab recorded (`markOwnObservation`, `isOwnObservation`), so that the
  alert a user's own reading raises gets no live toast.

`notifications` holds, on the Notifications API (#80): `api/notifications.ts` with the keys
(`["notifications", "notifications", ...]`, plus `unreadCount()`), one notification (`notificationQueryOptions`), the
unread count (`unreadNotificationCountQueryOptions`) and `invalidateNotifications`, which the live updates call when a
notification arrives. The notification center (`center/`, #82), for `notifications.inbox` (every persona):

- the header's bell (`NotificationBell`, which the root layout passes to the shell's `headerActions`): the unread
  count in its name ("Notifications, 3 unread"; "99+" past 99), and a popover panel with the ten newest, "Mark all
  read" and "View all". Opening a notification marks it read and follows its link inside the SPA.
- the inbox (`InboxPage`, `/inbox`, `?unread=true` for the unread only; `center/inbox-search.ts`): every notification,
  newest first, "Load more" on the cursor, mark read one by one or all at once. An unread one is tinted, bold and says
  "Unread" to a screen reader.
- the sidebar's Inbox counter is the unread count; both refresh on each `notificationReceived` push.

`coordination` holds, on the Coordination API (#77, #78): `api/tasks.ts` with the task keys (`["coordination",
"tasks", ...]`, `TaskListParams` from the API's list filters) and `invalidateTasks`, which the live updates call on
every `taskChanged` push, and `api/appointments.ts` (a case's appointments, propose, the transitions). With #82:

- the work queue (`tasks/TaskQueuePage.tsx`, `/tasks`), for `coordination.read`: the views "Assigned to me" (the
  default: the user's work), due soon, overdue, unassigned and everyone, as links in the address; the filters
  (`tasks/task-queue-search.ts`; the active statuses by default); a board with a column per status chosen, each read
  by its own query (`tasks/use-task-board.ts`, `status=<status>`, #305) with its own "Load more" and a count that ends
  in "+" while the API has more, or a list (TanStack Table) read in one query; each card or row with its priority, type, SLA (`components/TaskDue.tsx`: due in, overdue by, on a
  minute clock) and assignee. No drag and drop: a status changes only through its action.
- the task drawer (`tasks/TaskDrawer.tsx`, `?task=<id>`, so it deep-links): the task, where it comes from (the alert,
  the milestone), its actions and its history. Actions follow the state machine and the assignment rules
  (`tasks/task-actions.ts`): `coordination.write` starts, defers, resumes, completes and cancels (start takes an
  unassigned task); `coordination.assign` assigns ("Assign to me", or a subject in `AssignTaskDialog`). Every action
  sends the task's ETag; a `412` or `409` reads the task again and says why (`tasks/use-task-actions.ts`).
- the sidebar's Tasks counter (`components/task-nav-count.ts`, from `GET /v1/tasks:summarize?assignee=me`).
- the case page's Tasks tab (`tasks/CaseTasksTab.tsx`): the case's open tasks, linking to the queue and the drawer.
- the case page's Appointments tab (`appointments/CaseAppointmentsTab.tsx`): the case's appointments in start order,
  with a missed or overdue one flagged ("Needs attention") in words, not colour alone; with `coordination.write`, the
  propose form (`ProposeAppointmentForm`, `appointments/propose-appointment-schema.ts`, an `Idempotency-Key` per
  submission, optionally fulfilling an open milestone) and book, complete, cancel and mark no-show, each with the
  appointment's ETag (`appointments/use-appointment-actions.ts`). Book after the start and no-show before it are
  explained, not offered (`appointments/appointment-rules.ts`).

`insights` holds, on the Insights API (#86), the operations dashboard (`dashboard/DashboardPage.tsx`, `/insights`,
#87), for `insights.read` (Cora, Dr. Lee and Omar; the operations manager lands on it, [README, "Routing and
session"](../../README.md#routing-and-session)):

- `api/insights.ts`: the keys (`["insights", ...]`; the trends keyed by the range, the dates computed when the query
  runs), the four reads (`GET dashboard`, `alert-stats`, `task-sla`, `workload`), `invalidateInsights`, which the live
  updates call 2 and 10 seconds after an alert or task push, and `prefetchDashboard`, which the route's loader calls so
  the four reads start in parallel while the page's chunk loads. The figures poll every 30 seconds without a live
  connection and every 60 with one: an overdue task or a missed milestone changes with time alone, without a push.
- the key figures (`dashboard/KpiCards.tsx`): active cases, open alerts (critical in words and ringed, the escalated
  count), overdue tasks, missed milestones, upcoming appointments and the 30-day readmission risk proxy, which says it is
  a proxy over synthetic data, not a prediction. A card links to the filtered screen when the user may open it.
- the trends (`charts/`): alerts per day by severity and task SLA compliance over 7, 30 or 90 days, the range in the
  address (`?range=7d`, `dashboard/dashboard-range.ts`; 30 days is the default and left out), and the workload by
  assignee now. Each chart has a summary in words, a table and a key; the hatching tells neighbouring series apart
  without colour ([README, "Charts"](../../README.md#charts)). There is no user directory yet: the signed-in user's
  row is "You", the others the start of their user id.
- each part loads, fails ("Try again") and refreshes on its own (`dashboard/SectionState.tsx`); the header says when
  the figures were computed (`asOf`) and whether they are live. `data-dashboard-ready` marks the page once every part
  has answered (the E2E load timing).
- `testing/`: the MSW fake (`InsightsApiFake`, with the API's range rules) and the synthetic fixtures.

It also holds the case page's Timeline tab (`timeline/TimelineTab.tsx`, #88), for `insights.read`:

- `api/timeline.ts`: the case's timeline (`GET cases/{caseId}/timeline`) as an infinite query on the API's cursor, 25
  entries a page, keyed under `["insights", "timeline", caseId, {categories}]`, so the live updates' `invalidateInsights`
  refreshes it with the dashboard.
- the category filter (`timeline/TimelineFilters.tsx`, toggle buttons with `aria-pressed`) in the address
  (`?tab=timeline&category=alert,task`, `timeline/timeline-categories.ts`; none means every category).
- the entries grouped by UTC day (`timeline/timeline-days.ts`; "Today", "Yesterday", then the date), each day a heading
  and an ordered list. An entry says its category in words beside its icon and its severity in words ("Severity:
  Critical" for a screen reader), not by colour alone. The next page loads when the end of the list scrolls into view
  (`timeline/use-infinite-scroll.ts`) or from "Load more", for the keyboard; a status line says how many are shown.
- the loading, error ("Try again"), empty and filtered-empty ("Show every category") states, and "Refresh":
  insights projects the contexts' events a few seconds after they happen.
- `testing/timeline-fixtures.ts` and `timeline-handlers.ts`: synthetic entries written like the projector's summaries,
  and the MSW fake (`TimelineApiFake`, with the API's cursor and category rules).

`audit` holds, on the Audit API (#84), the audit explorer (`explorer/AuditLogPage.tsx`, `/audit`, #88) for
`audit.read` (Omar and Ava), and the case page's Audit tab (`case/CaseAuditTab.tsx`), a link to the explorer filtered
to the case:

- `api/audit-records.ts`: the records, newest first, as an infinite query on the API's cursor; one record with its
  payload and hashes; the chain's verification (`:verify`); and the export of a case's trail (`:export`), fetched with
  the API client (the BFF requires `X-CSRF: 1`) as a `Blob` and saved through an object URL (`api/file-saver.ts`) under
  the name the API gives (`audit-trail-<caseId>.csv`).
- the filters (`explorer/AuditFilters.tsx`, `explorer/audit-search.ts`): case, actor (whole UUIDs), event type (the
  contracts' event types by source, `explorer/audit-event-types.ts`, checked against `contracts/events`) and a range of
  UTC days, all in the address with the open record (`?record=`).
- the records' table and a record's detail sheet (`explorer/AuditRecordSheet.tsx`): every field, the payload as
  recorded and the record's link in the hash chain (sequence, previous hash, hash).
- the chain's status (`explorer/ChainStatusCard.tsx`), only for `audit.verify`: "Chain verified" or "Chain broken" in
  words, the first broken link and why, how many records verified, when it was checked, and "Verify again".
- the export (`explorer/ExportTrail.tsx`), only for `audit.export`, once the log is filtered to a case.
- `testing/`: the MSW fake (`AuditApiFake`: filters, cursor, verification, CSV export, the CSRF check) and the
  synthetic fixtures (an intact and a broken chain).

## Search params

A screen's filters and sort order live in the address (`/cases?status=active,onHold&patientRef=PT-9000`), so a link,
a bookmark, the back button or a reload restores them ([routing, "Search params"](../../README.md#search-params)). The feature
owns their schema, next to the page (`cases/case-list-search.ts`):

- A Zod schema (`zod/mini`) with a `catch` fallback for every param: an invalid or tampered value becomes the
  default, never an error page. A param without a value stays out of the address.
- The type (`CaseListSearch`) comes from the schema. The page reads the params with
  `getRouteApi("/cases/").useSearch()` and changes them by navigating, never through `useState`.
- A list paged by an opaque cursor keeps its pages out of the address: "Load more" (`useInfiniteQuery`), and a reload
  starts from the first page with the same filters.

## Calling the API

The client of each context is generated from its OpenAPI document (`pnpm api:generate`,
[shared/api/README.md](../shared/api/README.md)). `src/shared/api/examples/sample-context/example-items.ts` applies
every convention below to the template's sample API, with its tests next to it.

**Types come only from the OpenAPI document.** Import them from `@/shared/api/generated/<context>`, where every
schema is exported under its own name. ESLint rejects an interface, type or class named `*Dto`, `*Request` or
`*Response` anywhere in `src`, an import of `openapi-fetch` outside `src/shared/api`, a relative import of generated
code, and imports of OpenAPI fixtures (`apiContractRules` in `eslint.config.js`). A type that
exists only in the UI (filters, a view model) takes another name, such as `CaseFilters` or `CaseRow`.

**One key factory per resource** (`api/<resource>-keys.ts` or next to the queries):

```ts
export const caseKeys = createQueryKeys<CaseFilters>(
  "care-management",
  "cases",
);
// all ["care-management","cases"] · lists() · list(filters) · details() · detail(id)
```

Keys are never written by hand, so invalidation by prefix always matches.

**One `queryOptions` helper per read**, used by `useQuery`, `useSuspenseQuery`, `prefetchQuery` and the router's
loaders (`context.queryClient.query(...)`) alike:

```ts
export function caseQueryOptions(id: string) {
  return queryOptions({
    queryKey: caseKeys.detail(id),
    queryFn: ({ signal }) =>
      unwrap(
        careManagementApi.GET("/v1/cases/{id}", {
          params: { path: { id } },
          signal,
        }),
      ),
  });
}
```

Pass `signal`, so TanStack Query can cancel a request it no longer needs. The result type comes from the document, and
the `queryKey` types `queryClient.getQueryData`.

**One `mutationOptions` helper per write**, which invalidates exactly what the write changed, through the key
factory, and returns the invalidation so the mutation stays pending until the data has refetched:

```ts
export function closeCaseMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationFn: ({ id, idempotencyKey }: CloseCaseVariables) =>
      unwrap(
        careManagementApi.POST("/v1/cases/{id}/close", {
          params: {
            path: { id },
            header: { "Idempotency-Key": idempotencyKey },
          },
        }),
      ),
    onSuccess: (_, { id }) =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: caseKeys.detail(id) }),
        queryClient.invalidateQueries({ queryKey: caseKeys.lists() }),
      ]),
  });
}
// In the component: useMutation(closeCaseMutationOptions(useQueryClient()))
```

Generate the `Idempotency-Key` once per submit (`crypto.randomUUID()`) and reuse it when the user retries that submit
(`SubmissionKey` from `@/shared/api`, which the case intake and the record-observation form share).

A create that navigates to what it created (`openCaseMutationOptions`) seeds the detail query with the response
(`setQueryData`) and marks the lists stale without refetching them (`refetchType: "none"`), so the new page shows at
once and the list refetches when it is shown again.

**Optimistic concurrency (`ETag` / `If-Match`).** A resource the API versions (a case, a care plan) is read with
`unwrapVersioned`, which keeps the response's `ETag` next to the body in the cache (`{ data, etag }`), and a change
sends that ETag back in `If-Match` (`api/care-plan.ts`). The API answers the change with the resource and its new
ETag, which replaces the cached one (`setQueryData`, no refetch); what else the change touched is invalidated. A `412`
means someone changed the resource since it was read: refetch it and tell the user to retry, without blocking the
screen (`care-plan/CarePlanTab.tsx`).

**Errors are typed.** A failed call throws `ApiError` (with `status`, `title`, `detail`, `traceId` and the
validation `errors`), `UnauthorizedError` for a `401`, or `NetworkError`. In a form, `toFormErrors(error, { fields })`
gives one message per field plus the form-level messages; elsewhere, `toErrorNotice(error)` gives the toast text.
A `401` is handled once, by the router: `createAppRouter` (`src/app/router.tsx`) creates the query client with
`createQueryClient({ onUnauthorized })`, which starts the sign-in back to the current address. Screens do not
redirect themselves.

**Tests** go through the generated MSW handlers, which answer every operation with its OpenAPI example, and override
one handler with `server.use(...)` where a test needs another answer (an error, an empty list). See
[how to write tests §8](../../../../docs/testing/how-to-write-tests.md#8-frontend-tests-the-v2-spa).
