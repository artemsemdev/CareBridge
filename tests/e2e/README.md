# CareBridge end-to-end tests

Playwright tests in Chromium against the whole system ([#56](https://github.com/artemsemdev/CareBridge/issues/56),
[test strategy](../../docs/testing/test-strategy.md) layers 11 and 12, [ADR-019](../../docs/decisions/019-test-strategy-and-quality-gates.md)):
the BFF, the real Keycloak login page, the v2 SPA and the contexts behind it. Each
persona signs in as a person does, every visited page gets an axe scan, and nothing is mocked.

| Command             | What it runs                                                                                    |
| ------------------- | ----------------------------------------------------------------------------------------------- |
| `pnpm test:smoke`   | The tests tagged `@smoke`, without the setup project: the pull request gate (`e2e-smoke` in CI) |
| `pnpm test`         | Everything, the setup project first: what the on-demand full workflow runs (`e2e-full.yml`)     |
| `pnpm test:ui`      | Playwright's UI mode, to run and step through tests interactively                               |
| `pnpm report`       | Opens the HTML report of the last run (`playwright-report/`)                                    |
| `pnpm lint`         | ESLint (type-checked rules and `eslint-plugin-playwright`, which bans sleeps), zero warnings    |
| `pnpm typecheck`    | TypeScript 7 (`tsc --noEmit`)                                                                   |
| `pnpm format:check` | Prettier                                                                                        |

## Running the tests

Prerequisites: everything `aspire run` needs (.NET SDK, the Aspire CLI, Docker, Node.js and pnpm; see
[local development](../../docs/developer/local-development.md)), and the ASP.NET Core development certificate trusted
by the machine: `dotnet dev-certs https --trust`. The browser checks the BFF's certificate like any browser; on macOS
Chromium trusts the keychain, on Linux the NSS database in `~/.pki/nssdb` (see "CI" below for how to set it up).

```bash
cd tests/e2e
pnpm install
pnpm exec playwright install chromium

dotnet build ../../CareBridge.slnx   # the global setup runs the built AppHost: build first
pnpm test:smoke                       # or: pnpm test
```

### With the global setup (default)

Without `E2E_BASE_URL`, `global-setup.ts` brings the system up and down for the run (`support/apphost.ts`):

1. It generates a random password for each persona, the BFF client secret and every other Aspire parameter of the
   AppHost, and runs `dotnet run --project src/AppHost/CareBridge.AppHost --no-build --launch-profile http` with
   `--AppHost:PersistData=false` (no Docker volumes) and the parameters as
   `Parameters__<name>` environment variables. `dotnet run` hands the AppHost to the Aspire CLI, which does not pass
   `--configuration` on, so the build configuration (`E2E_BUILD_CONFIGURATION`) also goes in the `Configuration`
   environment variable, which MSBuild reads. `ASPIRE_SECRETS_FILE` points Aspire at a throwaway secrets file in
   `results/`, so the run never reads or writes your own Aspire secrets (`~/.aspire/secrets/carebridge-apphost`).
   It also raises the BFF's rate limit per user from 300 to 1200 requests a minute
   (`Bff__RateLimiting__PermitLimit`): four browsers at once, nearly all signed in as Cora, plus the seeding through
   the BFF as her, make several people's requests under one user. `tests/Bff.Tests` tests the limit itself. Against
   `E2E_BASE_URL` the environment's own limit applies. It also runs Care Management's milestone scheduler every 5
   seconds instead of every 15 minutes (`CareManagement__MilestoneScheduler__Interval`), so the missed-milestone
   journey sees a milestone missed seconds after its intake; against `E2E_BASE_URL` that journey is skipped.
2. It waits until a sign-in can work (`support/readiness.ts`): `/health/live` and `/health/ready` of the BFF, the SPA's
   `index.html` at `/`, `/bff/login` redirecting to Keycloak and Keycloak's login page loading.
3. It hands the persona passwords to the test workers as environment variables (`E2E_PASSWORD_CORA`, ...).
4. After the run it stops the AppHost as Ctrl+C would (SIGINT to its process group; SIGTERM and SIGKILL if it hangs),
   copies the Aspire log of the run to `results/aspire.log` with the generated secrets masked, and waits until every
   Docker container the run created is gone. If one is left after two minutes, the teardown fails and prints the
   `docker rm` command.

On a warm machine the AppHost is ready in about 35 seconds. The first run on a machine pulls the container images,
which takes longer: `E2E_STARTUP_TIMEOUT_SECONDS` (default 600) bounds the wait.

### Against a running environment

Set `E2E_BASE_URL` to test something that is already running: an `aspire run` you started yourself, or a deployed
environment (#59). Nothing is started or stopped; the global setup only waits until the environment is ready. The
tests sign in with that environment's persona passwords, which you provide:

```bash
# Read the generated passwords of your `aspire run` from the dashboard (the keycloak-*-password parameters).
export E2E_BASE_URL=https://localhost:7100
export E2E_PASSWORD_CORA=... E2E_PASSWORD_DR_LEE=... E2E_PASSWORD_OMAR=... E2E_PASSWORD_AVA=...
pnpm test
```

A deployed environment signs in through Microsoft Entra External ID instead of Keycloak (#60): set
`E2E_IDENTITY_PROVIDER=entra`, and the tests fill in Entra's sign-in pages (`support/pages/entra-login-page.ts`) with
each persona's e-mail address. The deploy workflow does this after every deployment, with the persona passwords from
the environment's Key Vault (`scripts/azure/post-deploy-smoke.sh`, [deploy workflow](../../docs/deployment/ci-cd.md#deploy-workflow)).
The Entra page object has not run against a real tenant yet.

### Environment variables

| Variable                      | Default                 | Meaning                                                                                      |
| ----------------------------- | ----------------------- | -------------------------------------------------------------------------------------------- |
| `E2E_BASE_URL`                | (none)                  | Test a running environment at this URL instead of starting the AppHost                       |
| `E2E_PASSWORD_<PERSONA>`      | set by the global setup | `CORA`, `DR_LEE`, `OMAR`, `AVA`; required with `E2E_BASE_URL`                                |
| `E2E_IDENTITY_PROVIDER`       | `keycloak`              | `entra` against a deployed environment: sign in through Entra External ID with e-mail        |
| `E2E_APPHOST_ARGS`            | (none)                  | Extra AppHost arguments, for example `--AppHost:StartDeviceSimulator=true`                   |
| `E2E_BUILD_CONFIGURATION`     | `Debug`                 | The configuration of the built AppHost (`Release` in CI)                                     |
| `E2E_STARTUP_TIMEOUT_SECONDS` | `600`                   | How long the global setup waits for the AppHost                                              |
| `E2E_IGNORE_HTTPS_ERRORS`     | `false`                 | Let the browser accept an untrusted certificate. Prefer trusting the development certificate |

## Layout

```text
tests/e2e
├── playwright.config.ts       Chromium; trace, video and screenshot on failure; retries and reporters on CI
├── global-setup.ts            starts the AppHost (or checks E2E_BASE_URL) and returns the teardown
├── support/
│   ├── environment.ts         the environment variables above
│   ├── apphost.ts             starting and stopping the AppHost
│   ├── readiness.ts           what "ready" means
│   ├── personas.ts            the four personas: name, role, navigation, landing screen, a forbidden screen,
│   │                          password variable
│   ├── expected-navigation.json   the screens, each persona's navigation and landing screen (see "Personas")
│   ├── fixtures.ts            `test` with the persona, axe, page object and seed fixtures
│   ├── flows.ts               sign-in from the home page; the access check per persona
│   ├── axe.ts                 the accessibility check
│   ├── seed.ts                the seeding contract
│   ├── care-management.ts     synthetic patient references and dates; openCase(seed)
│   ├── monitoring.ts          abnormal readings, recordReading(seed, ...), waitForAlerts(seed, ...)
│   ├── coordination.ts        waitForTasks(seed, ...): the tasks the alert-to-task policy creates
│   ├── live.ts                the SPA's live connection (#81) and the time an element first appears
│   ├── audit.ts               userIdOf(sub): a user's id in events and audit records; waitForAccessRecord(seed, ...),
│   │                          waitForCaseRecords(seed, ...): a case's records of these event types
│   └── pages/                 page objects: the app shell, the case list and case page, the Observations tab,
│                              the work queue, the Appointments tab, the notification center, the dashboard,
│                              the Timeline tab, the audit explorer, the sign-in pages, the demo's landing page and
│                              product tour
├── tests/
│   ├── auth.setup.ts          the setup project: signs each persona in once, saves .auth/<persona>.json
│   ├── journeys/              the five core journeys of the demo (#90), each across contexts and personas; see
│   │                          "The core journeys"
│   ├── smoke/                 @smoke: personas (sign-in, navigation, 403, sign-out) and the deep link
│   ├── care-management/       full suite: a coordinator completes a milestone (#67) and closes a case (#210)
│   ├── monitoring/            full suite: a coordinator records an abnormal reading, highlighted at once (#74);
│   │                          an alert raised while the queue is open appears without a reload within 2 s (#81)
│   ├── coordination/          full suite: an abnormal reading's task worked from unassigned to done in the work
│   │                          queue, and the case's Tasks tab; an appointment proposed, booked and completed (#82)
│   ├── notifications/         full suite: an alert's notification under the bell and in the inbox, marked read (#82)
│   ├── audit/                 full suite: Dr. Lee opens a case and Ava finds the access record in the audit log (#85);
│   │                          Ava sees the chain verified, reads a case's records and exports its trail as CSV (#88)
│   ├── insights/              full suite: the dashboard's open-alert figure grows after a reading, without a reload,
│   │                          and its load time, p50 and p95 over 20 loads: p95 under 1.5 s with
│   │                          E2E_ENFORCE_PERF_BUDGET=true, else under 5 s (a shared CI runner) (#87); a case's
│   │                          timeline shows its alert and task, filtered by category in the address (#88)
│   ├── shell/                 every screen per persona; the 404 page; WCAG 2.2 AA checks (accessibility.spec.ts)
│   ├── demo/                  @smoke: the demo's one-click persona sign-in and product tour (dismissed, restarted,
│   │                          finished); full suite: the persona switcher, Cora to Dr. Lee (#100). Skipped where the
│   │                          BFF's demo sign-in is off
│   ├── session/               a session that ends while the app is open
│   └── harness/               the seed fixture's contract
└── scripts/
    ├── summary.ts             the CI job summary, from results/results.json, with the run's flake rate
    ├── flake-rate.ts          the flake rate over a window of e2e-full runs (see "Flake rate")
    └── results.ts             Playwright's JSON results and the flake rate, shared by the two
```

## The core journeys

`tests/journeys/` holds the five journeys of #90: each one spec that walks the UI the way the demo shows it, across the
contexts, with its own synthetic data (so they run in parallel with everything else). The focused specs in the other
folders cover each screen's details; a journey covers the path through them, and asserts each context's part where the
user sees it, usually the case's timeline (Insights) or the audit trail.

- **`intake-to-plan-activated.spec.ts`** (`@smoke`; Cora): signed in through the form, Cora takes a patient in
  (diagnosis `J441`); the case opens Active with the COPD plan activated (the Location rewritten to the BFF's path), the
  Care plan tab lists the template's six milestones as upcoming, the timeline records the intake and the activation, and
  the caseload lists the case as Active.
- **`abnormal-observation-to-resolved.spec.ts`** (Cora, Dr. Lee): Cora records an abnormal heart rate on the
  Observations tab and the alert appears without a reload; she starts and completes its follow-up task in the work
  queue; Dr. Lee, in his own browser (`pageAs`), acknowledges and resolves the alert; the case has no open alert, and its
  timeline holds the reading, the alert, the in-app notification, the task's completion and the resolution.
- **`missed-milestone-to-satisfied.spec.ts`** (Cora): a case discharged five days ago. The milestone scheduler marks the
  48-hour call missed (Care plan tab), Monitoring raises a High missed-milestone alert (alert queue), Coordination
  creates "Follow up on missed milestone", Cora completes it, and the task's completion completes the milestone late;
  the timeline keeps both facts. It needs the 5-second scheduler of the global setup, so it is skipped against
  `E2E_BASE_URL`.
- **`appointment-no-show.spec.ts`** (Cora, Ava): a follow-up visit booked to start seconds later (through the API: the
  form takes whole minutes); once the start has passed, Cora marks it a no-show; Notifications tells her in the app
  (#269): the notification arrives under the header's bell and in her inbox, and links to the case's Appointments tab;
  and the missed appointment reaches the timeline and the audit trail.
- **`auditor-verifies-and-exports.spec.ts`** (Ava, Cora, Dr. Lee): Cora's case and abnormal reading, its alert and task,
  and Dr. Lee's read of the case (his own access record) all reach the audit log; Ava sees the chain verified and every
  context's records of the case, reads an access record in full, and exports the trail as CSV: every awaited record, in
  sequence order, each with its hash.

Only the first is `@smoke`: it guards the first write through the whole system and takes seconds, while the others wait
for asynchronous work in several contexts (up to a minute each) and need the setup project's saved sessions.

## Personas

The four synthetic personas of the realm (ADR-018 §4): Cora (care coordinator), Dr. Lee (clinician), Omar (operations
manager) and Ava (auditor). `support/personas.ts` describes each one: its Keycloak user name, the name and role the
shell shows, the navigation it must see and one screen its role does not grant (Omar's role grants every screen today,
so his smoke test opens the screens the others are denied instead).

The expected navigation is in `support/expected-navigation.json`, not imported from the SPA: the tests run outside the
SPA's build. The SPA's unit tests (`src/Frontend/src/shared/layout/navigation.test.ts`) compare the file with
`navigation.ts` and the personas' permissions, so the two cannot drift apart. When a screen is added, update both.

The file also has each persona's landing screen, which `/` shows once signed in (`landingByRole` in `navigation.ts`):
Home for Cora, Dr. Lee and Ava, the dashboard (Insights) for Omar (#87). `signInFromHome` and the specs that open `/`
expect `persona.landing`; `screenShown(screen, persona)` gives the screen a navigation link really shows.

There are three ways to be signed in:

- **Signing in in the test**, through the form: `signInFromHome(shell, login, persona)` (`support/flows.ts`). The
  smoke tests do this, as does any test that ends its session (sign-out, expiry).
- **A saved session**: the setup project (`tests/auth.setup.ts`) signs each persona in once per run and saves its
  cookies to `.auth/<persona>.json` (gitignored). `test.use({ persona: "cora" })` starts the test's browser with them.
  Never end a saved session in a test (sign out, `/bff/logout`): the other tests share it. `pnpm test:smoke` skips the
  setup project, so `@smoke` tests must sign in themselves.
- **The demo's one-click sign-in** (#100): with the BFF's demo sign-in on (the AppHost turns it on in run mode), the
  signed-out `/` is the persona landing page, and `DemoLandingPage.signInAs(persona)` signs a persona in with one
  click: the BFF fills in Keycloak's form itself. Only `tests/demo/` uses it, to test the demo; every other test signs
  in through the form or a saved session. `DemoLandingPage.isOffered` tells whether the environment has it.

## Writing a test

```ts
import { test } from "../../support/fixtures.ts";
import { screen } from "../../support/personas.ts";

test.describe("the inbox", () => {
  test.use({ persona: "cora" });

  test(
    "shows the inbox",
    { tag: "@smoke" },
    async ({ page, shell, signedInAs }) => {
      await page.goto("/inbox");
      await shell.expectScreen(screen("Inbox"), signedInAs); // also runs the axe check
    },
  );
});
```

- One spec per journey or area: a journey across contexts goes in `tests/journeys/`, a screen's details in its
  context's folder. Tag a test `@smoke` only when it guards something a pull request must never break and it is fast;
  the smoke run must stay under three minutes. `@quarantine` marks a
  quarantined flaky test (test strategy §6).
- Import `test` and `expect` from `support/fixtures.ts`, never from `@playwright/test`.
- Find elements by role and accessible name (`getByRole`, `getByLabel`); put locators and assertions for a page in its
  page object (`support/pages/`), not in the test.
- Wait with web-first assertions (`await expect(locator).toBeVisible()`). `waitForTimeout`, `networkidle` and `force`
  fail the lint.
- **Accessibility:** every page object method that waits for a page (`expectScreen`, `expectForbidden`,
  `expectNotFound`, `expectSignedOut`) runs `axe.check(page)`: WCAG 2.2 A and AA rules, every violation attached to the
  report, and a serious or critical one fails the test. A new page object must do the same. The identity provider's
  pages are not scanned (not CareBridge's markup).
- **Live updates:** the SPA receives pushes (#81), so a test also sees what other workers' tests do to the shared
  environment: an alert another test raises is toasted in every coordinator's browser. Assert on your own data, never
  on the absence of toasts. The browsers run with `prefers-reduced-motion: reduce` (`playwright.config.ts`): a toast
  then appears and closes without a fade, so an axe check never meets one half transparent.
- **Data:** each test creates what it reads through the `seed` fixture (`support/seed.ts`): `seed.api` is a request
  context on the BFF with the persona's session and `X-CSRF: 1`, so data goes through the same API, and the same
  authorization, as the SPA's. Data is synthetic only (ADR-010). A context's seeders take the seed:
  `openCase(seed)` (`support/care-management.ts`) opens a case with a random `PT-1…` reference and returns the API's
  answer. The case intake test creates its case through the form itself, since the intake is what it tests.
- **Several personas:** a test in which one persona acts and another seeds or checks the outcome takes `seedAs`:
  `await seedAs("ava")` is a seed with Ava's saved session, disposed after the test. The access audit test opens its
  case as Cora, reads it in the browser as Dr. Lee and reads the audit log as Ava. When the other persona works in a
  browser too, `await pageAs("drLee")` is a page in a browser context of its own with Dr. Lee's saved session and the
  project's options, closed after the test: in the abnormal-observation journey Cora works the task in `page` while
  Dr. Lee resolves the alert in his.
- **Waiting for another context:** when a step waits for work another context does asynchronously (an alert, a task, a
  milestone the scheduler moves, an audit record), wait for it through that context's API first (`waitForAlerts`,
  `waitForTasks`, `waitForMilestoneStatus`, `waitForCaseRecords`), every one or two seconds, then open the page: a
  failure then names the context that did not do its part, and the page is not reloaded in a loop (every persona's
  requests share the BFF's rate limit).

## Debugging a failure

- **Locally:** `pnpm test:ui`, or `pnpm exec playwright test --debug tests/smoke/deep-link.spec.ts`. `--headed` shows
  the browser. With an `aspire run` already up, `E2E_BASE_URL` skips the start-up.
- **The report:** `pnpm report` opens `playwright-report/`, with each failed test's error, steps, screenshot, video and
  trace.
- **The trace:** `pnpm exec playwright show-trace test-results/<test>/trace.zip` (or drop the file on
  https://trace.playwright.dev) shows every action with DOM snapshots, network and console.
- **The AppHost:** `results/apphost.log` is the `dotnet run` output; `results/aspire.log` is the Aspire log of the run,
  with every resource's output (BFF, Keycloak, Vite, migrators), secrets masked. While the run is going, the Aspire
  dashboard is on http://localhost:15000 (its login link is in `results/apphost.log`).
- **The containers:** the Aspire log has the AppHost's side of the containers, not what they print. Before it stops the
  AppHost, the teardown saves `docker logs` of the Service Bus emulator and its SQL Server in
  `results/containers/messaging.log` and `messaging-mssql.log`, after every run; when the start fails, every container's
  log too. `containers.txt` lists the run's containers and `stats.txt` their CPU and memory use when the AppHost was
  ready and before it stopped. Passwords are masked (the emulator logs its SQL connection string).
- **CI:** each run uploads `playwright-report/`, `test-results/` and `results/` as the `e2e-smoke` (pull requests) or
  `e2e-full` artifact, whatever the outcome, and the job summary lists the failed and flaky tests.

Traces, videos and screenshots contain what the browser saw and sent, including the persona's password typed into the
login form. In CI and locally that password is generated for the run and dies with it. Against a deployed environment
(#59), keep traces off for the sign-in or treat the artifacts as secret.

### The stack does not start: the Service Bus emulator

The usual way a run fails before any test is the Service Bus emulator (`messaging`) never passing its health check: the
databases, migrators, Keycloak and Mailpit are up, and every context API and the BFF stay `Waiting` until the global
setup gives up after `E2E_STARTUP_TIMEOUT_SECONDS` (#276). The start is bimodal: in the 18 `e2e-full` runs before #276
the emulator was healthy 30 to 41 seconds after its container started, or never (one run and its rerun, 10 minutes).
More waiting does not help, and the entities are within the emulator's quotas (21 topics of 50, at most 5
subscriptions per topic of 50, 7 AMQP connections of 10).

So the AppHost restarts the emulator once when it is not healthy 3 minutes after its container started
(`CareBridgeServiceBusEmulatorWatchdog` in `src/AppHost/CareBridge.Hosting`, `AppHost:ServiceBusEmulatorRestartAfter`).
The emulator drops and recreates its databases on every start, so the restart is a clean second attempt. It is logged
in `results/aspire.log`: the stuck attempt's last 60 lines (the restart replaces the container, and its Docker log
with it), a warning "restarting it once (#276)", then either "is healthy N s after its container started" or, if the
restart did not help, an error and no further restart, so a real failure still fails the run. An emulator that exited
instead (it gives up when its SQL Server does not answer for about two minutes) is started again the same way. The emulator's image is the one Aspire pins (`servicebus-emulator:2.0.1`) and its SQL Server's is
pinned too (`SqlServerImageExtensions`), so neither changes between two runs of one commit.

When it happens, read `results/containers/messaging.log` (the emulator: its SQL health check, the database set-up and
the entities it creates, ending in "Emulator Service is Successfully Up!" when it worked) and `messaging-mssql.log`,
and `stats.txt` for memory.

## CI

- **`e2e-smoke`** in `.github/workflows/ci.yml`, on every pull request and push to `master`: builds the solution,
  prepares the tests (`.github/actions/prepare-e2e`: pnpm, Node.js, `pnpm install --frozen-lockfile`, Chromium with its
  system dependencies, the development certificate), lints, type-checks and format-checks this project, and runs
  `pnpm test:smoke`.
- **`e2e-full.yml`**, on demand only (Actions → Run workflow): the whole suite.

Both run with `CI=true`: one retry (a test that passes on it is reported as flaky, never as passed), `forbidOnly`, and
the JUnit and JSON results in `results/`. The job summary (`scripts/summary.ts`) lists the failed and the flaky tests
and the run's flake rate. The certificate: `dotnet dev-certs https --trust` puts the development certificate in the
OpenSSL trust folder (`SSL_CERT_DIR`, for .NET) and in every NSS database it finds with `certutil`; the action creates
Chromium's, `~/.pki/nssdb`, first. The browser then trusts the certificate without `ignoreHTTPSErrors`.

### Flake rate

The acceptance criterion of #90 is a flake rate under 2 % over two weeks (test strategy §6). It is measured over the
`e2e-full` runs of the window (the full suite, on manual dispatch and before each release; the smoke runs of pull
requests do not count):

- **Flake rate** = the tests that passed only on the retry (Playwright's `flaky`) ÷ the tests that ran (passed, failed
  or flaky; skipped tests did not run), summed over the runs. A test that failed on both attempts is a failure, not a
  flake: it fails the run and is triaged as such (test strategy §7).
- **Per run**, the job summary prints it: "Flake rate: 1.25 % (1 flaky of 80 run)".
- **Over the window**, `node scripts/flake-rate.ts` (default: the last 14 days; `--days`, `--branch master`) lists the
  runs through the GitHub CLI (`gh run list --workflow e2e-full.yml`), downloads each run's `e2e-full` artifact
  (`gh run download`, kept 14 days, the length of the window), reads its `results/results.json` and prints a Markdown
  table per run with the total and whether it is under the target (`pnpm flake-rate` runs the same). Given files
  (`node scripts/flake-rate.ts a/results.json b/results.json`), it reads those instead. Run it before a release and put
  its output in the release checklist; a run without results (cancelled, or failed before the tests) is listed and left
  out.

## Supply chain

pnpm with the same settings as `src/Frontend` (`pnpm-workspace.yaml`): a 7-day `minimumReleaseAge`,
`trustPolicy: no-downgrade`, `strictPeerDependencies`, no install scripts (`allowBuilds`), and `pmOnFail: ignore` so the
lockfile stays readable for dependency review. `@playwright/test` is pinned to the exact version `src/Frontend` uses;
CI fails when they differ. Dependabot proposes updates weekly (`.github/dependabot.yml`), the Playwright packages as
their own group. TypeScript is installed as in `src/Frontend`: `typescript` is TypeScript 6 for typescript-eslint and
`@typescript/tsc7` provides the `tsc` of TypeScript 7 (src/Frontend/README.md, "TypeScript 7 and typescript-eslint").
