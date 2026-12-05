# CareBridge web (v2 SPA)

The v2 single-page app ([#51](https://github.com/artemsemdev/CareBridge/issues/51)): React 19 with the React Compiler,
TypeScript (strict, `noUncheckedIndexedAccess`), Vite 8, Tailwind CSS 4 and pnpm. Stack and version policy:
[ADR-015](../../docs/decisions/015-technology-stack-and-version-policy.md). It is the only UI: the legacy v0.6 SPA was
deleted at the last cutover ([#89](https://github.com/artemsemdev/CareBridge/issues/89)).

## Run it

Prerequisites: Node.js 24 or 26 (LTS) and pnpm. The exact pnpm version is pinned in `package.json`
(`packageManager`). Install pnpm through corepack, which downloads that version and checks its hash:
`npm install --global corepack && corepack enable pnpm` (Node.js 25 and later no longer bundle corepack).

```bash
cd src/Frontend
pnpm install
pnpm dev            # Vite dev server on http://localhost:5173
```

Or run it with the whole stack from the repository root with `aspire run`: the AppHost starts it as the `web`
resource and installs the packages first ([local development](../../docs/developer/local-development.md)). Open it
through the BFF at https://localhost:7100, which proxies the dev server (hot reload included) and adds the sign-in.

| Script                              | What it does                                                                                                                                         |
| ----------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------- |
| `pnpm dev`                          | Vite dev server with Fast Refresh                                                                                                                    |
| `pnpm build`                        | Type-check, then the production build into `dist/`                                                                                                   |
| `pnpm preview`                      | Serves `dist/` locally                                                                                                                               |
| `pnpm lint`                         | ESLint (typescript-eslint `strict-type-checked` + `stylistic-type-checked`, React Hooks, React Compiler and TanStack Query rules); any warning fails |
| `pnpm typecheck`                    | `tsc -b` with TypeScript 7                                                                                                                           |
| `pnpm test`                         | Vitest: every unit and component test once (the `unit` project, jsdom)                                                                               |
| `pnpm test:watch`                   | Vitest in watch mode: re-runs the tests affected by each change                                                                                      |
| `pnpm test:coverage`                | Every unit and component test with V8 coverage and the coverage gates; reports in `coverage/`                                                        |
| `pnpm storybook`                    | Storybook on http://localhost:6006, with the Accessibility panel and the test widget                                                                 |
| `pnpm build-storybook`              | The static Storybook into `storybook-static/`                                                                                                        |
| `pnpm test:storybook`               | Every story as a test in headless Chromium, light and dark: render, play function, axe (see "Storybook")                                             |
| `pnpm test:visual`                  | The visual regression tests in the Playwright container, against `storybook-static/` (see "Visual regression tests")                                 |
| `pnpm test:visual:update`           | Writes new visual baselines; review them before committing                                                                                           |
| `pnpm test:a11y`                    | The accessibility checks against `storybook-static/`: reflow, keyboard, reduced motion, ARIA snapshots (see "Accessibility checks")                  |
| `pnpm test:a11y:update`             | Writes new ARIA snapshots; review them before committing                                                                                             |
| `pnpm test:mutation`                | StrykerJS mutation testing of `src/features` (`MUTATION_FEATURE=<feature>` for one folder); a reported trend (see "Tests")                           |
| `pnpm format` / `pnpm format:check` | Prettier (with the Tailwind CSS class sorter) writes / checks every file                                                                             |
| `pnpm api:generate`                 | Regenerates the typed API client and its MSW handlers from the OpenAPI documents in `openapi.config.ts` (see "API client")                           |
| `pnpm api:check`                    | Regenerates into a temporary folder and fails if the committed client is out of date                                                                 |

CI runs `pnpm install --frozen-lockfile`, `api:check`, `lint`, `typecheck`, `format:check`, `test:coverage`,
`test:storybook` and `build` in the `web` job, a required check, then checks that the generated route tree is
committed (see "Routing"). `build-storybook`, `test:visual` and the accessibility checks run in the `web-visual` job,
also required, on an arm64 runner.

## Layout

```text
src/
├── main.tsx            Entry point: mounts <App /> into #root
├── app/                The app itself: root component, router, route-level pages and states, providers, global CSS
├── routes/             The file routes (TanStack Router): one file per address, thin (see "Routing")
├── routeTree.gen.ts    The route tree, generated from routes/ by the router plugin (committed, never edited)
├── features/           One folder per bounded context (see features/README.md)
├── shared/             Code shared by features: ui, api, auth, layout, lib (see shared/README.md)
└── test/               Test utilities and the Vitest setup, used by tests only (see "Tests")
```

Tests and stories sit next to the code they test (`AppShell.tsx` → `AppShell.test.tsx`, `AppShell.stories.tsx`).

Import from `src` with the `@/` alias (`import { App } from "@/app/App"`). It is defined twice and must stay in sync:
`paths` in `tsconfig.app.json` and `resolve.alias` in `vite.config.ts`.

Tailwind CSS 4 is configured in CSS (`src/app/index.css`); there is no `tailwind.config.js` or PostCSS config.

## Tests

Vitest 5 runs the unit and component tests in jsdom, with React Testing Library, user-event, the jest-dom matchers,
MSW for the API and axe-core for accessibility ([#55](https://github.com/artemsemdev/CareBridge/issues/55)). How to
write them: [how to write tests §8](../../docs/testing/how-to-write-tests.md#8-frontend-tests-the-v2-spa).

| File                                                 | Role                                                                                                     |
| ---------------------------------------------------- | -------------------------------------------------------------------------------------------------------- |
| `vitest.config.ts`                                   | Extends `vite.config.ts` (so the React Compiler and the `@` alias apply in tests), jsdom, coverage       |
| `coverage-thresholds.ts`                             | The line coverage gates: 70 % on `src/features/**` (ADR-019), 60 % on all of `src`                       |
| `tsconfig.test.json`                                 | Type-checks the tests and `src/test` apart from the app, so the test-only types never reach the app code |
| `src/test/setup.ts`                                  | Runs before every test file: jest-dom and axe matchers, MSW server lifecycle, cleanup after every test   |
| `src/test/render.tsx`                                | `renderWithProviders`: renders inside `AppProviders` with a fresh query cache; returns `user`            |
| `src/test/router.tsx`                                | `renderRoute(path, { user })`: the whole app on a memory history, signed in as a persona or anonymous    |
| `src/test/query-client.tsx`                          | `createTestQueryClient` (the app's defaults, no retries) and `createQueryWrapper` for `renderHook`       |
| `src/test/msw/handlers.ts`, `src/test/msw/server.ts` | The default MSW handlers (features' and the ones generated from OpenAPI) and the Node server             |
| `src/test/axe.ts`                                    | `axe()` and the `toHaveNoViolations` matcher                                                             |
| `scripts/coverage-summary.ts`                        | Markdown coverage summary for CI (`node scripts/coverage-summary.ts` after `pnpm test:coverage`)         |

Choices worth knowing:

- **Explicit imports, no globals.** Tests import `describe`, `it`, `expect` and `vi` from `vitest`, so ESLint's
  type-aware rules see real types. Testing Library's automatic cleanup needs globals, so `src/test/setup.ts` calls
  `cleanup()` itself.
- **jsdom, not happy-dom.** jsdom is what React Testing Library, user-event and axe-core are developed and tested
  against. Neither has layout: color contrast and screenshots are checked in a real browser (Storybook, #52;
  Playwright, #56).
- **MSW 3.** A request without a handler fails the test (`onUnhandledFrame: "error"`; MSW 2 called the option
  `onUnhandledRequest`).
- **axe-core directly, not `vitest-axe`.** `vitest-axe` has had no stable release since 0.1.0 (2022); its 1.0
  pre-releases date from January 2025 and pull in Vitest 3 packages. The matcher is twenty lines in `src/test/axe.ts`.
  `color-contrast` is off in jsdom, which cannot compute colors.
- **Coverage.** V8 coverage of every file under `src` except `main.tsx`, the tests, `src/test`, the test-only
  `testing/` folders, stories, type-only files, the generated API client and the generated route tree; files no test
  imports count as 0 %. The `src/features` gate applies since #54 added the first feature file. Branch numbers include
  the React Compiler's memoization branches, which is why the gates are on lines.
- **Projects.** `vitest.config.ts` defines three Vitest projects: `unit` (jsdom: the tests above, with the coverage
  gates) and `storybook` and `storybook-dark` (the stories in Chromium, see "Storybook"). The scripts select them with
  `--project`, so the coverage gates measure the unit tests only.
- **Browser APIs in jsdom.** Components built on Radix UI and cmdk call `matchMedia`, `ResizeObserver` and
  `scrollIntoView`, which jsdom lacks: call `stubMatchMedia()` and `stubLayoutApis()` from
  `src/shared/testing/browser-apis.ts` in a `beforeEach` (Vitest removes the stubs after each test).
- **Mutation testing.** `pnpm test:mutation` runs StrykerJS on `src/features` (#95): `stryker.config.js` mutates the
  feature code and runs the `unit` project's related tests against each mutant (`vitest.mutation.config.ts`, which
  adds `src/test/mutation-setup.ts` and longer timeouts). The HTML report is
  `../../artifacts/mutation/Frontend.features/reports/mutation-report.html`. The score is a trend, not a gate
  (ADR-019); the mutation workflow runs one job per feature (`.github/workflows/mutation.yml`, test strategy §4.5).
- **Pre-commit.** lefthook's `test-web` job runs `vitest related --run --project unit` on the staged `.ts`/`.tsx`
  files.

## API client

The SPA calls the bounded contexts only through the BFF, on its own origin under `/api/<context>/...`
([ADR-018](../../docs/decisions/018-identity-oidc-bff.md)), with a client generated from each context's OpenAPI
document ([#53](https://github.com/artemsemdev/CareBridge/issues/53)). The details are in
[src/shared/api/README.md](src/shared/api/README.md); the conventions for features (query keys, `queryOptions`,
mutations, errors) in [src/features/README.md](src/features/README.md).

- **Generated, committed, checked.** `pnpm api:generate` runs [openapi-typescript](https://openapi-ts.dev/) on every
  document listed in `openapi.config.ts` and writes `src/shared/api/generated/<context>.ts` (types, plus the
  context's [openapi-fetch](https://openapi-ts.dev/openapi-fetch/) client) and MSW handlers built from the
  documents' examples. `pnpm api:check` fails CI when the committed files are out of date.
- **No hand-written API types.** Features import request and response types from
  `@/shared/api/generated/<context>`; ESLint rejects types named `*Dto`, `*Request` or `*Response` and other routes
  to API shapes (`apiContractRules` in `eslint.config.js`). A breaking API change therefore fails `pnpm typecheck`
  once regenerated.
- **Every request** is same-origin (`credentials: "same-origin"`) and carries `X-CSRF: 1`. A failure throws a typed
  `ApiError` built from the RFC 9457 problem details (`UnauthorizedError` for a `401`), or a `NetworkError`.
- **TanStack Query 5** caches the server state (`AppProviders`), with `createQueryClient`'s defaults: a 30 s
  `staleTime`, retries for network errors and `408`/`429`/`502`/`503`/`504` only, none for mutations.

### Adding a bounded context

1. The context's build commits its OpenAPI snapshot to `contracts/openapi/<context>.v1.json`
   ([API conventions §6](../../docs/developer/api-conventions.md#openapi-snapshots-for-the-spa)).
2. Add one line to `apiContexts` in `openapi.config.ts`:
   `{ name: "care-management", source: "../../contracts/openapi/care-management.v1.json" }`. The name is the BFF route
   segment, in kebab-case.
3. Run `pnpm api:generate` and commit `src/shared/api/generated`. The context's types and its client
   (`careManagementApi`) are ready to import, and its MSW handlers are registered for every test.
4. When the context's API changes, update its snapshot, run `pnpm api:generate` again and fix what `pnpm typecheck`
   reports.

The first context, care-management, is registered (#66), and monitoring with it (#74); coordination, notifications,
insights and audit (#88) followed. The `carebridge-context`
template's sample API (`src/shared/api/__fixtures__/sample-context.v1.json`, marked as an example everywhere it
appears) stays as the pipeline's own test fixture.

## Routing and session

The SPA routes with [TanStack Router](https://tanstack.com/router) 1 and file-based routes
([#54](https://github.com/artemsemdev/CareBridge/issues/54), [ADR-015](../../docs/decisions/015-technology-stack-and-version-policy.md)).
The user comes from the BFF's session ([ADR-018](../../docs/decisions/018-identity-oidc-bff.md)); the SPA never sees a
token.

| Address                                                      | Route file                 | Guard: permission (navigation.ts) | Page                                                                            |
| ------------------------------------------------------------ | -------------------------- | --------------------------------- | ------------------------------------------------------------------------------- |
| `/`                                                          | `routes/index.tsx`         | none                              | Home; signed out: a Sign in prompt                                              |
| `/inbox?unread=`                                             | `routes/inbox.tsx`         | `notifications.inbox`             | Inbox (#82): mark read, mark all read; the header's bell for the same users     |
| `/cases?status=&dischargedFrom=&dischargedTo=&patientRef=`   | `routes/cases.index.tsx`   | `cases.read` (`routes/cases.tsx`) | Case list and intake (#66); New case needs `cases.write`                        |
| `/cases/$caseId?tab=&range=&category=`                       | `routes/cases.$caseId.tsx` | `cases.read` (`routes/cases.tsx`) | Case detail (#67); status changes: `cases.write`, milestones `careplans.write`  |
| `/alerts?status=&severity=&type=&escalated=&caseId=`         | `routes/alerts.tsx`        | `alerts.read`                     | Alert queue (#75); acknowledge and resolve need `alerts.triage`                 |
| `/tasks?view=&layout=&status=&priority=&type=&caseId=&task=` | `routes/tasks.tsx`         | `coordination.read`               | Work queue (#82); actions `coordination.write`, assigning `coordination.assign` |
| `/appointments`                                              | `routes/appointments.tsx`  | `coordination.read`               | Placeholder: a case's appointments are on its Appointments tab (#82)            |
| `/insights?range=`                                           | `routes/insights.tsx`      | `insights.read`                   | Operations dashboard (#87): key figures, trends over 7, 30 or 90 days, workload |
| `/audit?caseId=&actorId=&eventType=&from=&to=&record=`       | `routes/audit.tsx`         | `audit.read`                      | Audit explorer (#88); chain status `audit.verify`, CSV export `audit.export`    |
| `/admin`                                                     | `routes/admin.tsx`         | `admin.config`                    | Placeholder: no settings can be changed from the app                            |
| anything else                                                | (none)                     | none                              | The 404 page, in the shell                                                      |

**Landing per role** (`landingByRole`, `src/shared/layout/navigation.ts`): a signed-in user who opens `/` (after the
sign-in, which returns to `/`, from the Home link or from the address) is sent to the role's default screen, with
`replace`, so the back button does not return to `/`. Only the operations manager (Omar) has one: the dashboard,
`/insights`. Coordinators (Cora), clinicians (Dr. Lee) and administrators (Ava) stay on Home, which links to their
screens. A role whose landing screen it may not open stays on Home too. `tests/e2e/support/expected-navigation.json`
lists the landing screen of each persona.

The case page's Observations tab (#74, `?tab=observations&range=48h`) is listed only for `observations.read`, and its
record form shown only for `observations.record` (coordinators and clinicians, ADR-018 §4). Its Alerts tab (#305,
`?tab=alerts`, the case's unresolved alerts and links to the alert queue) is listed only for `alerts.read`. Its Tasks and
Appointments tabs (#82, `?tab=tasks`, `?tab=appointments`) are listed only for `coordination.read`
(`caseTabPermissions`); proposing and changing an appointment needs `coordination.write`. Its Timeline tab (#88,
`?tab=timeline&category=alert,task`) is listed only for `insights.read`, and its Audit tab, a link to the audit explorer
filtered to the case (`/audit?caseId=`), only for `audit.read` (the operations manager: the auditor reads no case).

The audit explorer (#88, `/audit`) is for `audit.read` (Omar and Ava). Its filters and the record open in its detail
sheet are search params. The hash chain's status ("Chain verified" or "Chain broken", with the first broken link and
when it was checked) is shown and requested only with `audit.verify`, and the CSV export of a case's trail only with
`audit.export`: the auditor, Ava. The export is a `fetch` through the API client (the BFF requires `X-CSRF: 1` on
`/api`, which a plain link cannot send), saved from a `Blob` through an object URL as `audit-trail-<caseId>.csv`.

### How it fits together

- **File routes.** `@tanstack/router-plugin` (first in `vite.config.ts`) reads `src/routes` and writes the route tree
  to `src/routeTree.gen.ts` whenever Vite starts (`pnpm dev`, `pnpm test`, `pnpm build`, Storybook). The file is
  committed, so `pnpm typecheck` works from a clean checkout; never edit it. CI fails when the committed tree differs
  from the one the build generates. With `autoCodeSplitting`, each route's components are their own chunk, loaded on
  the first visit; the route's guard and search schema stay in the main bundle so a navigation is checked before the
  chunk loads. React and React DOM are a chunk of their own (`codeSplitting.groups`), cached across deployments.
- **The router** is created in `src/app/router.tsx` (`createAppRouter`), together with its query client, and
  registered for types (`Register`), so `Link`, `useNavigate` and `useSearch` only accept addresses that exist.
  `App` renders it inside `AppProviders` and `ThemeProvider`.
- **Router context.** Every route gets `queryClient` (for loaders: `context.queryClient.query(options)`). The root
  route's `beforeLoad` adds `session`: the user from `/bff/user`, or `null`. A guard adds the non-null `user`.
- **The shell** is the root route's component (`src/app/routing/RootLayout.tsx`): #52's `AppShell` with the session's
  user, the router's path, the breadcrumbs of the matched routes (`staticData: { breadcrumb: "Cases" }`), placeholder
  navigation counts, and `onNavigate` set to the router, so sidebar, breadcrumb and command palette links navigate
  without a page load. Each persona sees only the navigation items its permissions allow (`visibleNavigation`).
- **Route-level states** (`src/app/routing`), the router's defaults for every route: `RoutePendingComponent` (#52's
  skeleton, after 1 s), `RouteErrorComponent` (#52's problem details with "Try again", which reruns the guards and
  loaders), `NotFoundPage` (404) and `ForbiddenPage` (403). When `/bff/user` itself fails, the root route shows
  `RootErrorComponent`, a page without the shell.

### Session, sign-in and sign-out

- **The session** (`src/shared/auth/session.ts`): `sessionQueryOptions()` fetches `GET /bff/user` same-origin with
  `X-CSRF: 1` and checks the body with a Zod schema (`zod/mini`, `parseCurrentUser`); roles and permissions the SPA
  does not know are dropped. `401` means anonymous (`null`); any other failure is an error, never "signed out". The
  query is `staleTime: "static"`: the session starts and ends only with a full page load.
- **Sign in** (the header's button, or a guard): a full browser navigation, `window.location.assign`, to
  `/bff/login?returnUrl=<path and query>`, never `fetch` or a router navigation. The BFF accepts only local return
  URLs; `loginUrl` sends any other to `/`.
- **Sign out** (the user menu): `POST /bff/logout` with `X-CSRF: 1`, then `window.location.assign(logoutUrl)`, which
  ends the session at the identity provider and returns to `/` (a `logoutUrl` that is not local becomes `/`). A failed
  sign-out shows a toast and leaves the user signed in.
- **A session that expires while the app is open**: the next API call gets `401`, `UnauthorizedError` reaches
  `createQueryClient({ onUnauthorized })`, and the router's handler starts the sign-in, once, back to the current
  path and query. Screens do not handle `401` themselves.
- **The demo** (#100, `src/shared/demo`, `src/shared/tour`, `src/app/demo`): with the BFF's demo sign-in on
  (`GET /bff/demo/personas` answers; the AppHost turns it on in `aspire run`), the signed-out `/` is the persona
  landing page, whose cards `POST /bff/demo/sign-in` with `X-CSRF: 1` and navigate to the BFF's callback URL it
  returns (local URLs only). Off, `/` is the plain signed-out home page. The user menu's "Switch persona" signs out
  and leaves the chosen persona in `sessionStorage`, and the landing page signs it in when the sign-out is back. The
  product tour (`ProductTour`, its steps per role in `src/app/demo/tour-steps.ts`) starts once after a one-click
  sign-in and from the user menu. The synthetic-data banner shows on every page, with the demo data's last reset from
  `GET /bff/demo/status` (#99). The tests and stories mock all three (`src/shared/demo/testing`); by
  default the demo sign-in is off and the status `404`.
- **No development user.** Every build reads the user from the BFF, so the app needs the BFF: run it with
  `aspire run` and open https://localhost:7100. `pnpm dev` on its own has no BFF behind `/bff/user` and shows
  "CareBridge could not start"; work on components in Storybook, which uses the demo personas.

### Guards

`src/app/routing/guards.ts`, called from a route's `beforeLoad`:

- `requireNavAccess(id, options)` for a top-level screen: the permission of the screen's item in
  `src/shared/layout/navigation.ts`, so a link and its screen always need the same permission.
- `requireSignedIn(options)` for a route any signed-in user may open.
- **Anonymous:** the sign-in redirect above, then the route stops (`SignInRequiredError`, shown as "Redirecting you to
  sign in…"). A preload only stops, it never redirects.
- **Signed in without the permission:** `ForbiddenError`, shown as the 403 page in the shell, at the same address.
- Guards decide what the UI shows. They protect nothing: every service checks the permission itself (ADR-018 §3).

### Live updates

While a user is signed in, the SPA holds one SignalR connection to the BFF's hub, `/bff/hubs/live` (#81; the hub, its
groups and the events that feed it are in `src/Bff/CareBridge.Bff/README.md`). An alert the simulator raises shows
in an open queue without a reload.

- **Where:** `useLiveUpdates(session)` (`src/app/live/use-live-updates.ts`), called once by the root layout
  (`RootLayout`), which does nothing without a session and stops the connection on unmount. The work is in
  `startLiveUpdates` (`src/app/live/live-updates.ts`). It is app code, not shared code, because it composes features.
  The connection itself, its payload schemas and its state are in `src/shared/live`.
- **The connection** (`createLiveConnection`): same origin, WebSockets or long polling (the BFF turns server-sent
  events off), `X-CSRF: 1` on the negotiate and long-polling requests (a browser cannot add a header to the WebSocket
  upgrade; the BFF checks its `Origin`), the session cookie. The hub is server-to-client only: the SPA never invokes a
  hub method.
- **Pushes carry ids, not data.** `alertChanged` (`change`, `alertId`, `caseId`, `severity`, and the `observationId`
  of a raised alert that came from a reading), `notificationReceived` (`notificationId`, `alertId`, `caseId`) and
  `taskChanged` (`change`, `taskId`, `caseId`, `priority`, `status`, `assignedToYou`). Each payload is checked with a
  Zod schema (`src/shared/live/live-events.ts`); one that does not match is ignored.
- **Invalidation, through each feature's own helper** (a feature's query keys stay its own):

  | Push                          | Helper                                                  | Keys                                                                 |
  | ----------------------------- | ------------------------------------------------------- | -------------------------------------------------------------------- |
  | `alertChanged`                | `invalidateAlerts` (monitoring)                         | `["monitoring", "alerts"]`: the queue, the counters, a case's alerts |
  | `notificationReceived`        | `invalidateNotifications` (notifications)               | `["notifications", "notifications"]`: the inbox, the unread count    |
  | `taskChanged`                 | `invalidateTasks` (coordination)                        | `["coordination", "tasks"]`                                          |
  | `alertChanged`, `taskChanged` | `invalidateInsights` (insights), 2 and 10 seconds later | `["insights"]`: the dashboard's figures and charts, a case timeline  |

  Insights counts a change from the same events, on its own subscription, so it may not have counted it yet when the
  push arrives: the dashboard reads its figures again 2 and 10 seconds after an alert or task push
  (`insightsRefreshDelaysMs`). Pushes while those reads are pending join them, so a burst costs two reads at most.

  After a reconnect, or a start that follows a failure, all four are invalidated: pushes sent while the connection
  was down are lost, and the BFF does not replay them.

  Pushes of one feature within a second share their refetches (`liveRefetchWindowMs`): the first refetches at once,
  the others once together at the end of the window. Every page shows the Alerts, Tasks and Inbox counters, so a burst
  of alerts would otherwise cost each open tab several requests per alert, and a user with a few tabs open would reach
  the BFF's rate limit of 300 requests a minute.

- **Reconnect:** SignalR's automatic reconnect, and the hook's own restarts (a failed first start, a connection the
  server closed, for example when the session expired), wait 0, 2, 5, 10 and then 30 seconds, ±20 % jitter, and never
  give up while the page is open (`nextLiveRetryDelay`). A start after the session has ended fails until the user signs
  in again; the next API call's `401` starts that sign-in.
- **Toasts** (sonner): a new **critical** or **high** alert ("Critical alert raised", "High-severity alert raised",
  with a link to the case's alerts; PHI-free), and **each notification sent to the user**, with the subject and text
  read from `GET /v1/notifications/{id}` and a "View" link (local links only). The toast id is `alert:<alertId>`, so the
  alert's toast and the notification about the same alert show as one. Medium and low alerts, acknowledgements,
  resolutions, escalations and tasks update the screens without a toast.
- **Not the user's own action:** recording a reading remembers its observation id (`markOwnObservation`, monitoring);
  an alert raised from it, and the notification about that alert when it arrives after the alert's push, get no toast:
  the record form already says the reading is abnormal.
- **Reduced motion:** sonner's own stylesheet turns its transitions and animations off under
  `prefers-reduced-motion` (`use-live-updates.test.tsx` pins the rule), so a toast appears and leaves without motion.
- **Polling as the fallback:** the queue and the counters (and a case's alerts outside the 2-second burst after a
  reading) use `liveRefetchInterval(30_000)`: every 30 seconds while the connection is down, every 5 minutes while it
  is up, as a safety net for a lost push. When the connection drops, the hook refetches the alert queries, which brings
  them back to 30 seconds at once. Polling stays because the BFF's subscription is best effort (a push is lost while a
  BFF restarts), and so the screens stay current where WebSockets and long polling are both blocked.
- **The state** (`connected`, `reconnecting`, `disconnected`): `useLiveConnectionState()` in a component,
  `getLiveConnectionState()` elsewhere, for a "live" indicator.
- **Tests** never open a connection: `src/test/setup.ts` replaces `liveConnectionFactory.create` with
  `FakeLiveConnection` (`src/shared/live/testing`), whose `start()` waits for `connect()` or `failStart()`, so a test
  is offline (polling) unless it connects. `createdLiveConnections` gives a test the fake to push events with `emit`.

### Search params

A list keeps its filters in the address, so a link, a bookmark, the back button or a reload restores it:

- The feature declares a schema (`caseListSearchSchema` in `src/features/care-management`), with Zod's `catch`
  fallbacks: an invalid value (`?status=archived`, `?dischargedFrom=yesterday`) is dropped instead of an error, and
  the router writes the corrected address back. A filter that is not set is not in the address (`/cases`).
- The page reads them with `useSearch` (`getRouteApi("/cases/").useSearch()`) and changes them by navigating
  (`navigate({ search: (previous) => ({ ...previous, status: "active" }) })` or a `Link`). It never copies them into
  `useState`: the address is the only state. (A text box keeps what is being typed until the debounce writes it.)
- The case list's order is in the address too (`?sort=status`, #207): the sortable column headers are buttons that set
  it, the sorted column carries `aria-sort`, and the API sorts (`GET /v1/cases?sort=`). The default order
  (`-dischargeDate`, newest discharge first) is left out of the address, like a filter that is not set, and "Clear
  filters" keeps the order.
- The case list's pages are not in the address: the API pages with an opaque, forward-only cursor and no total, so the
  list shows "Load more" (`useInfiniteQuery`), and a reload starts again from the first page with the same filters and
  order.
- A page's open tab is a search param too (`/cases/{id}?tab=care-plan`, `caseDetailSearchSchema`), with the default
  tab left out. Switching tabs navigates with `replace: true`, so the tabs add no history entries and the back button
  leaves the page.
- Deep links survive a reload because the BFF serves `index.html` for every path without a file extension, as the
  Vite dev server does. A path segment with a dot (`/files/report.pdf`) would be a missing file (`404`) instead, so
  routes avoid dots in paths.

### Adding a route

1. A top-level screen gets its entry in `src/shared/layout/navigation.ts` (label, `href`, icon, group and the ADR-018
   permission). The sidebar, the command palette, the guard and the guard tests all read it.
2. Create the route file, named after the address (`src/routes/care-plans.tsx` → `/care-plans`,
   `src/routes/cases.$caseId.tsx` → `/cases/:caseId`; see the
   [file naming conventions](https://tanstack.com/router/latest/docs/framework/react/routing/file-naming-conventions)).
   Keep it thin: options only, the page comes from its feature.

   ```tsx
   import { createFileRoute } from "@tanstack/react-router";
   import { requireNavAccess } from "@/app/routing/guards";
   import {
     carePlanSearchSchema,
     carePlansQueryOptions,
   } from "@/features/care-management";
   import { CarePlansPage } from "@/features/care-management/care-plans/CarePlansPage";

   export const Route = createFileRoute("/care-plans")({
     staticData: { breadcrumb: "Care plans" },
     validateSearch: carePlanSearchSchema,
     beforeLoad: (options) => requireNavAccess("care-plans", options),
     loader: ({ context }) =>
       context.queryClient.query(carePlansQueryOptions()),
     component: CarePlansPage,
   });
   ```

   ESLint (`@tanstack/eslint-plugin-router`) checks the order of the options, which the type inference depends on.
   Import the page from its own module, not from the feature's `index.ts`: a page in the main bundle cannot be split.

3. Run `pnpm dev`, `pnpm test` or `pnpm build` once: the plugin adds the route to `src/routeTree.gen.ts`. Commit it.
4. Test the page and its search params with `renderRoute` ([how to write tests, "Router tests"](../../docs/testing/how-to-write-tests.md#router-tests));
   the guard matrix in `src/app/routing/guards.test.tsx` covers every navigation item and persona already.

## Design system

The design system ([#52](https://github.com/artemsemdev/CareBridge/issues/52)) is [shadcn/ui](https://ui.shadcn.com)
on Radix UI, owned in the repository: the components are source files in `src/shared/ui`, added with the shadcn CLI
(`pnpm dlx shadcn@4.23.0 add <component>`, configured by `components.json`) and then maintained like our own code.

| Folder              | Holds                                                                                                        |
| ------------------- | ------------------------------------------------------------------------------------------------------------ |
| `src/shared/ui`     | The shadcn/ui primitives (button, dialog, dropdown menu, sidebar, command, ...) and `status-badge.tsx`       |
| `src/shared/layout` | The app shell: `AppShell`, sidebar, header, user menu, breadcrumbs, command palette, and `navigation.ts`     |
| `src/shared/states` | Loading skeletons, empty states, the error boundary and `ProblemDetailsAlert`                                |
| `src/shared/theme`  | `ThemeProvider`, `useTheme`, `ThemeToggle`, and the contrast check of the tokens                             |
| `src/shared/auth`   | The `/bff/user` shape (`CurrentUser`), the ADR-018 permissions and the four demo personas (Storybook, tests) |

Rules for components:

- **Semantic tokens only.** Use `bg-background`, `text-muted-foreground`, `bg-status-critical` and so on, never raw
  colors (`bg-red-600`, hex values): only the tokens switch with the theme and are checked for contrast.
- **Edits to shadcn files** are marked with a `CareBridge:` comment, so that a later `shadcn add --overwrite` can be
  reviewed against them. So far: no cookie in `sidebar.tsx` (the sidebar state is not persisted), `SidebarInset`
  renders a `<div>` (the shell owns the `<main>` landmark), a fixed skeleton width instead of `Math.random()` (stable
  screenshots), the toaster reads our `useTheme` instead of `next-themes`, and `useIsMobile` uses
  `useSyncExternalStore` (React Compiler rules).
- **Accessibility.** Icons next to text are `aria-hidden`; an icon-only button has an `aria-label`. Status never
  depends on color alone: every `StatusBadge` tone has its own icon and a text label.

### Design tokens

Every token is a CSS custom property in `src/app/index.css`: the light theme on `:root`, the dark theme on `.dark`.
`@theme inline` maps them to Tailwind utilities.

| Tokens                                                                                                  | Use                                                                  |
| ------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------- |
| `background`, `card`, `popover`, `primary`, `secondary`, `muted`, `accent`, `destructive`, `foreground` | Surfaces, and the text on them (`*-foreground`)                      |
| `border`, `input`, `ring`                                                                               | Borders, form control outlines, focus rings                          |
| `chart-1` to `chart-5`                                                                                  | Data series: distinct hues, each at least 3:1 against the background |
| `status-critical`, `status-high`, `status-medium`, `status-info`, `status-success`                      | Alert severities and success, each with `-foreground` and `-muted`   |
| `sidebar-*`                                                                                             | The sidebar's own surfaces                                           |
| `--radius` (and the derived `radius-sm` to `radius-4xl`)                                                | Corner radius                                                        |
| `--spacing` (Tailwind's 4 px grid), `--header-height`                                                   | Spacing and the shell's fixed sizes                                  |
| `font-sans` (Geist, self-hosted through @fontsource), `font-mono`                                       | Typography, with Tailwind's type scale (`text-xs` to `text-4xl`)     |

A status color is the strong color (text and icons on the page, or a solid fill: `bg-status-critical`), its
`-foreground` is the text on that fill, and its `-muted` a tinted surface that the strong color sits on as text.
`SeverityBadge` maps the alert severities (critical, high, medium, informational) to them.

Contrast (WCAG 2.2 AA) is checked twice. `src/shared/theme/tokens.test.ts` computes the ratio of every token pair the
components use, from the values in `index.css`: 4.5:1 for text, 3:1 for `input`, `ring` and the chart colors, in both
themes. The Storybook tests run axe, `color-contrast` included, on every story in a real browser, in both themes. To
change a color, change it in `index.css` and run `pnpm test` and `pnpm test:storybook`. The story "Foundations/Design
tokens" shows them all.

### Theming and dark mode

Dark mode is class-based: the `dark` class on `<html>` switches the tokens. The preference is light, dark or system,
the default, which follows `prefers-color-scheme`, including changes while the page is open. The theme menu (in the
header when signed out, in the user menu when signed in) stores the choice in `localStorage` (`carebridge-theme`).

There is no flash of the wrong theme, and no inline script:

1. `index.html` loads `public/theme-init.js` with a classic `<script src>` in `<head>`. It is render-blocking, so it
   runs before the first paint: it reads the stored preference (or the system setting) and sets the class.
2. It is a file served from the app's origin, so the BFF's Content Security Policy (#49) can say `script-src 'self'`,
   with no `'unsafe-inline'`, no nonce and no hash to keep in step with the script.
3. `<meta name="color-scheme" content="light dark">` lets the browser paint its canvas and form controls in the right
   scheme before the stylesheet arrives.
4. Once React runs, `ThemeProvider` (`src/shared/theme`) takes over the class and the preference.

`theme-init.js` is plain JavaScript (it is not built) and must agree with `src/shared/theme/theme.ts`:
`theme-init.test.ts` runs it against the same key, values and class, and checks that `index.html` has no inline
script. For the CSP of #49: Radix UI and Sonner insert `<style>` elements at run time, so `style-src` needs
`'unsafe-inline'` or a nonce passed to them.

### The app shell

`AppShell` (`src/shared/layout/AppShell.tsx`) is the frame of every screen. Render it inside a `ThemeProvider`.

```tsx
<AppShell
  user={user} // CurrentUser from /bff/user ({ sub, name, roles, permissions }), or null when signed out
  currentPath={pathname} // selects the active navigation item and the default breadcrumb
  counts={{ alerts: 4, inbox: 2 }} // optional counters next to navigation items
  breadcrumbs={[{ label: "Cases", href: "/cases" }, { label: "CB-1042" }]} // optional; default: the active item
  onNavigate={navigate} // where navigation, breadcrumb and command palette links go; default: a full page load
  onSignIn={signIn} // optional: a Sign in button when user is null
  onSignOut={signOut} // optional: the Sign out item of the user menu
>
  {page}
</AppShell>
```

- **Navigation** comes from `src/shared/layout/navigation.ts`: one entry per top-level screen, with the ADR-018
  permission it needs (`null`: any signed-in user). `visibleNavigation(user)` filters it; the sidebar and the command
  palette show the result, grouped. The route guards (`requireNavAccess`) use the same entries, so a link and its
  screen always need the same permission.
- **Header:** the sidebar toggle (also ⌘B / Ctrl+B), the breadcrumbs, the page's header actions (`AppShell`'s
  `headerActions`: the root layout passes the notification bell to users with `notifications.inbox`, #82), the command
  palette button and the user menu (name, role, theme, sign out).
- **Command palette:** ⌘K / Ctrl+K, or the header button. It lists the screens the user may open and matches their
  names and keywords ("triage" finds Alerts).
- **Accessibility:** a "Skip to content" link first in the tab order, then the `banner`, `navigation` ("Main",
  "Breadcrumb") and `main` landmarks. The page renders inside an error boundary in `main`, so a failing page leaves
  the navigation usable.
- **Signed out** (`user` is `null`): no navigation and no command palette; the app name, the theme menu and, with
  `onSignIn`, a Sign in button.
- **Toasts:** call `toast(...)` from `sonner`; the shell renders the toaster.

- **Links:** sidebar and breadcrumb links are real `<a href>` elements. With `onNavigate`, a plain left click calls
  it instead of loading the page (`linkClickHandler`); a click with a modifier key or the middle button keeps the
  browser's behavior (new tab, new window). On a phone, the navigation sheet closes after a navigation.

In the app, the root route's `RootLayout` renders the shell with the session's user and the router's path,
breadcrumbs and navigation ([Routing and session](#routing-and-session)).

### Charts

The vitals charts of the Observations tab (#74, `src/features/monitoring/observations`) are a small custom SVG, not a
chart library. The repository had none, and these charts are one kind: a line of readings over time on shaded threshold
bands, with a mark per reading. Drawing that is about 200 lines (`VitalsChartSvg.tsx`, with the scales, ticks and band
regions as pure, unit-tested functions in `chart-geometry.ts`), and it brings no dependency, so nothing new has to pass
the supply-chain settings below.

- **Why not Recharts**, the usual React choice: it would be the first dependency of its kind, with a dozen packages of
  its own (Redux Toolkit, react-redux, Immer and the d3 modules among them), each under `minimumReleaseAge` and
  `trustPolicy`, for features these charts do not use (tooltips, zoom, animation, many chart types). Its accessibility
  layer makes points focusable, but the text alternatives below are needed anyway.
- **Accessibility is in the page, not the drawing.** Each chart is a `<figure>` whose caption has a text summary (the
  latest reading, the range of values, how many readings are abnormal, by severity); the SVG is one image
  (`role="img"`) named by the title and described by the summary. "Show table" reveals every reading in a TanStack
  Table, reachable with the keyboard, with its grade in words. Colour is never the only signal: each severity has its
  own mark shape (downward triangle, triangle, diamond, square) and each band a text label, both named in the chart's
  key.
- **Tokens, not colours.** The SVG uses the design tokens as Tailwind classes (`fill-status-high-muted`,
  `stroke-chart-1`), so it follows the theme and the token contrast checks like any other component.
- **Times in UTC.** Like the case page's dates, the times on the tab are UTC and say so; the record form takes its time
  in UTC too.
- **The dashboard's charts** (#87, `src/features/insights/charts`) follow the same rules: stacked bars per day (alerts
  by severity, tasks completed on time and late, `StackedBarsSvg.tsx`) and horizontal bars per assignee (workload),
  about 300 lines with their geometry and texts in unit-tested `.ts` files. Each has a summary in words ("12 alerts
  raised in the last 30 days: 2 critical, …"), a "Show table" fallback with every number, and a key. Colour is not the
  only cue between neighbouring series: alternate series are hatched (`SeriesPatterns`), in the bars and in the key.
- Adopt a library (Recharts, or visx for lower-level pieces) when a screen needs what these charts leave out: tooltips,
  zoom and brushing, lines and bars on one chart, or other chart types.

### Loading, empty and error states

- `LoadingSkeleton` (`list`, `table`, `cards`): a placeholder in the shape of the content, announced once as a status.
- `EmptyState`: an icon, a title (heading level 2 to 4), a description and a next step.
- `ErrorBoundary` and `ProblemDetailsAlert`: a render error becomes an RFC 9457 problem with its title, status,
  detail, validation errors and trace ID. An `ApiError` (#53) is worded by `toErrorNotice`, as in toasts: a `4xx`
  shows the API's title and detail, a `5xx` a generic message with the trace ID. Other errors show their message in
  development builds only.

## Storybook

Storybook 10 with the Vite builder (`.storybook/`): stories for every shared component, the states, the tokens and
the shell for each persona (Cora, Dr. Lee, Omar, Ava) and signed out. The toolbar switches the theme. Storybook 11
was released on 1 December 2026 and is still inside the 7-day cooldown (`minimumReleaseAge`).

Every story is a test (`pnpm test:storybook`), run by
[`@storybook/addon-vitest`](https://storybook.js.org/docs/writing-tests/integrations/vitest-addon) in headless
Chromium (Vitest browser mode with Playwright), once per theme: the `storybook` and `storybook-dark` projects in
`vitest.config.ts`. A story passes when it renders, its `play` function passes and axe reports no violation
(`parameters.a11y.test` is `"error"` in `.storybook/preview.tsx`); in a real browser `color-contrast` runs too. The
same tests run from Storybook's test widget. The addon was chosen over the test-runner because it needs no running
Storybook, shares the Vitest configuration and is the integration Storybook develops now.

How to write stories: [how to write tests, "Stories and visual tests"](../../docs/testing/how-to-write-tests.md#stories-and-visual-tests).

## Visual regression tests

`pnpm test:visual` (the `visual` project of `playwright.config.ts`) takes a Playwright screenshot of every story tagged `visual` (`tags: ["visual"]`), in the light and
the dark theme, and compares it pixel for pixel with its baseline in `tests/visual/__screenshots__`
(`playwright.config.ts`, `tests/visual/stories.spec.ts`). It tests the static Storybook, so build it first.

Screenshots depend on the browser build, the fonts, the font rendering and the CPU architecture, so the tests always
run in the official Playwright image, `mcr.microsoft.com/playwright:v<version>-noble` with the installed
`@playwright/test` version, as `linux/arm64`. `scripts/visual-tests.ts` starts the container (Docker is required).
arm64 runs natively on Apple silicon and on CI's arm64 runner (the `web-visual` job). On an x86-64 machine Docker
would have to emulate arm64, which is slow and may not run Chromium reliably; there, take the baselines from CI
(below). The amd64 image is no alternative on Apple silicon: under emulation (QEMU), its Chromium crashes.

To update the baselines after an intended visual change, on Apple silicon:

```bash
pnpm build-storybook
pnpm test:visual:update
git status tests/visual   # then look at every changed image before committing it
```

Without an arm64 machine, push the change: when `web-visual` fails, it uploads the screenshots it took as the
`visual-baselines` artifact. Review them and commit them to `tests/visual/__screenshots__`.

A failed run writes the expected, actual and diff images to `test-results/` and an HTML report to `playwright-report/`
(CI uploads both as `visual-test-report`). Keep the set small: tag a story `visual` only when it shows something no
other visual story does (one overview per component family, the shell per persona). An update of Playwright changes
the image, so expect to update the baselines with it.

## Accessibility checks

The SPA targets WCAG 2.2 AA; the audit, its results and the manual screen-reader checklist are in
[docs/accessibility.md](../../docs/accessibility.md). Besides axe on every story (`pnpm test:storybook`) and in the
component tests, `tests/a11y` checks in Chromium what needs a real browser and a layout, against the static Storybook
(build it first; no AppHost):

| Spec                     | What it checks                                                                                                                                                                                                                                                                        |
| ------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `reflow.spec.ts`         | Every story at 320 px (400 % zoom) and 640 px (200 %): no horizontal scrolling of the page, and axe at 320 px (WCAG 1.4.10)                                                                                                                                                           |
| `keyboard.spec.ts`       | In both themes: every Tab stop shows an opaque focus indicator that nothing covers, Tab leaves the story, the skip link, the shell's Tab order, and dialogs, sheets, menus, the command palette and the notification popover from the keyboard (closed with Escape, focus given back) |
| `motion.spec.ts`         | With `prefers-reduced-motion: reduce`, dialogs, sheets, skeletons and the sidebar do not animate; without it they do                                                                                                                                                                  |
| `aria-snapshots.spec.ts` | The accessibility tree (roles, names, states) of 22 stories, against the YAML in `tests/a11y/__snapshots__`                                                                                                                                                                           |

`playwright.config.ts` has two projects, `visual` and `a11y`. `pnpm test:a11y` runs the second on the host's
Chromium; CI runs it in the Playwright container after the visual tests, as `node scripts/visual-tests.ts
--project=a11y` (the specs do not compare pixels, so the host is fine locally). When a name or a role changes on
purpose, update the snapshots with `pnpm test:a11y:update` and review the YAML diff. A failed run's report is in
`playwright-report/` (CI uploads it with the visual report).

## TypeScript 7 and typescript-eslint

`pnpm typecheck` (and so `pnpm build`) runs TypeScript **7.0** (the native `tsc`). ESLint runs on **TypeScript 6.0**:

- TypeScript 7.0 ships no compiler API (7.1 is expected to bring a new one), and typescript-eslint 8.74, the current
  release, supports `typescript >=4.8.4 <6.1.0`. Its type-aware rules load the API with `require("typescript")`.
- So, as the [TypeScript 7.0 announcement](https://devblogs.microsoft.com/typescript/announcing-typescript-7-0/)
  recommends, both are installed with npm aliases:
  - `typescript` is `npm:@typescript/typescript6`, Microsoft's package that re-exports the TypeScript 6 API (and
    provides a `tsc6` command). typescript-eslint gets 6.0 through it.
  - `@typescript/tsc7` is `npm:typescript@7`, which provides the `tsc` command.
- The announcement names the TypeScript 7 alias `@typescript/native`. typescript-eslint 8.74 declares an optional
  peer dependency of that name for its experimental tsgo backend, which needs TypeScript 7.1, so pnpm would report
  7.0 as an unmet peer. The alias is therefore called `@typescript/tsc7`. The `@typescript` scope belongs to
  Microsoft, so the name cannot be taken by another package.
- Both compilers read the same `tsconfig` files, which use only options that TypeScript 6 and 7 both accept (no
  `baseUrl`, explicit `types`).
- Dependabot may not propose updates for aliased packages. If the two aliases fall behind, update them by hand with
  `pnpm update typescript @typescript/tsc7`.

Moving to TypeScript 7 only, once typescript-eslint supports it (watch its
[dependency versions](https://typescript-eslint.io/users/dependency-versions) page):

1. `pnpm remove @typescript/tsc7` and `pnpm add -D typescript@^7` (replaces the alias).
2. Update typescript-eslint to the release that supports TypeScript 7.
3. Run `pnpm install`, `pnpm lint`, `pnpm typecheck` and `pnpm build`, then remove this section.

## Supply-chain settings

pnpm 12 reads its settings from `pnpm-workspace.yaml` (each one is explained there):

- `minimumReleaseAge: 10080`: only versions published at least 7 days ago are installed, the same cooldown as
  Dependabot. pnpm picks the newest version in range that is old enough, and fails when there is none (for example
  `pnpm add vite@<a version released yesterday>`). A frozen install checks every lockfile entry again.
  `minimumReleaseAgeExclude` lets a security fix in before then, one exact version at a time, with its advisory
  (cross-spawn 7.1.2, minimatch 11.0.10); remove each entry once the version is 7 days old.
- `overrides`: forces a fixed version of a vulnerable transitive dependency when no release of its parent depends on
  one, scoped to that parent. Remove an entry once the parent allows a fixed version itself. The entries:
  - the glob of Storybook's `@joshwooding/vite-plugin-react-docgen-typescript`, from 13 to 14.0.6+, which also replaces
    its minimatch 10 with minimatch 11 (GHSA-qxr8-q827-836c, GHSA-g3hv-75wg-m249, GHSA-c859-jr93-m5j4);
  - the minimatch of StrykerJS (`@stryker-mutator/core`), from 10 to 11.0.10+ (GHSA-g3hv-75wg-m249,
    GHSA-c859-jr93-m5j4, GHSA-3924-r96c-gp9w);
  - the qs of StrykerJS's `typed-rest-client`, from 6.15.1 to 6.16.1+ (GHSA-4mjr-xmp4-gh2g, GHSA-6pq8-jhm2-2vcw,
    GHSA-q8mj-m7cp-5q26, GHSA-x5fp-wj9c-mxmx).
- `trustPolicy: no-downgrade`: a version published with weaker trust evidence than its predecessors fails the install.
- `strictPeerDependencies: true`: peer dependency mismatches fail the install. The one accepted mismatch,
  `peerDependencyRules`, lets openapi-typescript 7.13 (which declares `typescript: ^5.x`) use TypeScript 6.
- `allowBuilds`: no dependency may run install scripts. pnpm 12 blocks them by default and fails on any package that
  has one and is not listed here. The one entry, `esbuild: false` (a Storybook dependency), denies esbuild's
  postinstall explicitly so that the install does not fail: the script only checks the platform binary, which pnpm
  installs as an optional dependency anyway.
- `permissions`: what a dependency may do besides being installed (`pnpm permissions list`). TanStack Router's two
  packages and TanStack Table request `skills` (instructions for AI coding assistants, which pnpm would copy into the
  project); all three are denied, so an install changes nothing outside `node_modules`.
- `pmOnFail: ignore`: keeps `pnpm-lock.yaml` a single YAML document, which GitHub's dependency graph (and so the
  `dependency-review` check) can read. pnpm's default would add a second document that records pnpm's own version.
  pnpm is pinned instead by `packageManager` in `package.json`, with the SHA-512 of its tarball, which corepack
  verifies.

Commit `pnpm-lock.yaml` with every dependency change. CI installs with `--frozen-lockfile`, which fails when the
lockfile does not match `package.json`. Dependabot proposes updates weekly (`.github/dependabot.yml`).

## Production hosting

In production the BFF ([ADR-018](../../docs/decisions/018-identity-oidc-bff.md), [#49](https://github.com/artemsemdev/CareBridge/issues/49))
serves the `pnpm build` output from the same origin as the API, so the browser needs no CORS and keeps only the BFF's
session cookie. Locally, Aspire runs the Vite dev server instead, and the BFF proxies it.

- **How the build gets there.** `aspire publish`/`deploy` builds this project (`pnpm build`) and copies `dist/` into
  the BFF's container image under `wwwroot` (`PublishWithContainerFiles` in the AppHost). There is no separate web
  app or static-site host in Azure.
- **Caching.** Files under `/assets/` carry a content hash in their name and are served with
  `Cache-Control: public, max-age=31536000, immutable`. `index.html` and every other file are served with
  `Cache-Control: no-cache`, so a deployment is picked up on the next navigation.
- **Client-side routes.** Any path without a file extension that is not `/api`, `/bff` or a health endpoint returns
  `index.html`, so TanStack Router handles deep links, query string included. A missing file (a path with an extension) is `404`, never
  `index.html`.
- **Content Security Policy.** `default-src 'self'; script-src 'self'; style-src 'self'`, and no inline scripts or
  styles. Vite's production build emits none; keep it that way: no inline `<script>`, no `style` attributes set from
  HTML strings, no third-party origins. Images and fonts may be `data:` URLs (Vite inlines small assets). See the
  [BFF README](../Bff/CareBridge.Bff/README.md) for the full policy.
- **Calling the BFF.** Use relative URLs (`/api/{context}/...`, `/bff/user`), send `X-CSRF: 1` on every request and
  `credentials: 'same-origin'` (the default). On `401`, navigate to `/bff/login?returnUrl=<current path>`; never
  follow it with `fetch`. Sign out with `POST /bff/logout` (with `X-CSRF: 1`), then navigate to the `logoutUrl` in its
  JSON response, which ends the session at the identity provider too. `src/shared/auth/session.ts` and the API
  client's `onUnauthorized` (#53) wrap this; see [Routing and session](#routing-and-session).
