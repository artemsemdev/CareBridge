# CareBridge end-to-end tests

Playwright tests in Chromium against the whole system ([#56](https://github.com/artemsemdev/CareBridge/issues/56),
[test strategy](../../docs/testing/test-strategy.md) layers 11 and 12, [ADR-019](../../docs/decisions/019-test-strategy-and-quality-gates.md)):
the BFF, the real Keycloak login page, the v2 SPA and, optionally, the legacy v0.6 stack under `/legacy/`. Each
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
   `--AppHost:PersistData=false` (no Docker volumes), `--AppHost:IncludeLegacy=<E2E_LEGACY>` and the parameters as
   `Parameters__<name>` environment variables. `dotnet run` hands the AppHost to the Aspire CLI, which does not pass
   `--configuration` on, so the build configuration (`E2E_BUILD_CONFIGURATION`) also goes in the `Configuration`
   environment variable, which MSBuild reads. `ASPIRE_SECRETS_FILE` points Aspire at a throwaway secrets file in
   `results/`, so the run never reads or writes your own Aspire secrets (`~/.aspire/secrets/carebridge-apphost`).
   It also raises the BFF's rate limit per user from 300 to 1200 requests a minute
   (`Bff__RateLimiting__PermitLimit`): four browsers at once, nearly all signed in as Cora, plus the seeding through
   the BFF as her, make several people's requests under one user. `tests/Bff.Tests` tests the limit itself. Against
   `E2E_BASE_URL` the environment's own limit applies.
2. It waits until a sign-in can work (`support/readiness.ts`): `/health/live` and `/health/ready` of the BFF, the SPA's
   `index.html` at `/`, `/bff/login` redirecting to Keycloak and Keycloak's login page loading, and `/legacy/` with
   the legacy stack.
3. It hands the persona passwords to the test workers as environment variables (`E2E_PASSWORD_CORA`, ...).
4. After the run it stops the AppHost as Ctrl+C would (SIGINT to its process group; SIGTERM and SIGKILL if it hangs),
   copies the Aspire log of the run to `results/aspire.log` with the generated secrets masked, and waits until every
   Docker container the run created is gone. If one is left after two minutes, the teardown fails and prints the
   `docker rm` command.

On a warm machine the AppHost is ready in about 35 seconds. The first run on a machine pulls the container images,
which takes longer: `E2E_STARTUP_TIMEOUT_SECONDS` (default 600) bounds the wait.

By default the global setup starts the **v2 stack only** (`AppHost:IncludeLegacy=false`): the smoke tests do not need
the legacy RabbitMQ, services and gateway, and a failing legacy service cannot block them. Set
`E2E_LEGACY=true` to start the whole AppHost and run the `/legacy/` tests. On macOS, port 5000 (the legacy gateway's) is
taken by AirPlay Receiver; move the gateway with `E2E_APPHOST_ARGS="--AppHost:LegacyGatewayPort=5100"`.

### Against a running environment

Set `E2E_BASE_URL` to test something that is already running: an `aspire run` you started yourself, or a deployed
environment (#59). Nothing is started or stopped; the global setup only waits until the environment is ready. The
tests sign in with that environment's persona passwords, which you provide:

```bash
# Read the generated passwords of your `aspire run` from the dashboard (the keycloak-*-password parameters).
export E2E_BASE_URL=https://localhost:7100
export E2E_PASSWORD_CORA=... E2E_PASSWORD_DR_LEE=... E2E_PASSWORD_OMAR=... E2E_PASSWORD_AVA=...
export E2E_LEGACY=true   # if the legacy stack runs there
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
| `E2E_LEGACY`                  | `false`                 | Start (or expect) the legacy stack and run the `/legacy/` tests                              |
| `E2E_IDENTITY_PROVIDER`       | `keycloak`              | `entra` against a deployed environment: sign in through Entra External ID with e-mail        |
| `E2E_APPHOST_ARGS`            | (none)                  | Extra AppHost arguments, for example `--AppHost:LegacyGatewayPort=5100`                      |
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
│                              the Timeline tab, the audit explorer, the sign-in pages
├── tests/
│   ├── auth.setup.ts          the setup project: signs each persona in once, saves .auth/<persona>.json
│   ├── smoke/                 @smoke: personas (sign-in, navigation, 403, sign-out) and the deep link
│   ├── care-management/       @smoke: a coordinator opens a case and sees its activated care plan (#66);
│   │                          full suite: a coordinator completes a milestone (#67) and closes a case (#210)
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
│   ├── shell/                 every screen per persona; the 404 page
│   ├── session/               a session that ends while the app is open
│   ├── legacy/                the legacy SPA under /legacy/ (E2E_LEGACY only)
│   └── harness/               the seed fixture's contract
└── scripts/summary.ts         the CI job summary, from results/results.json
```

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

There are two ways to be signed in:

- **Signing in in the test**, through the form: `signInFromHome(shell, login, persona)` (`support/flows.ts`). The
  smoke tests do this, as does any test that ends its session (sign-out, expiry).
- **A saved session**: the setup project (`tests/auth.setup.ts`) signs each persona in once per run and saves its
  cookies to `.auth/<persona>.json` (gitignored). `test.use({ persona: "cora" })` starts the test's browser with them.
  Never end a saved session in a test (sign out, `/bff/logout`): the other tests share it. `pnpm test:smoke` skips the
  setup project, so `@smoke` tests must sign in themselves.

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

- One spec per journey or area (#90 adds the five core journeys). Tag a test `@smoke` only when it guards something a
  pull request must never break and it is fast; the smoke run must stay under three minutes. `@quarantine` marks a
  quarantined flaky test (test strategy §6).
- Import `test` and `expect` from `support/fixtures.ts`, never from `@playwright/test`.
- Find elements by role and accessible name (`getByRole`, `getByLabel`); put locators and assertions for a page in its
  page object (`support/pages/`), not in the test.
- Wait with web-first assertions (`await expect(locator).toBeVisible()`). `waitForTimeout`, `networkidle` and `force`
  fail the lint.
- **Accessibility:** every page object method that waits for a page (`expectScreen`, `expectForbidden`,
  `expectNotFound`, `expectSignedOut`) runs `axe.check(page)`: WCAG 2.2 A and AA rules, every violation attached to the
  report, and a serious or critical one fails the test. A new page object must do the same. The identity provider's
  pages are not scanned (not CareBridge's markup); the legacy SPA's violations are reported, not enforced.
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
  case as Cora, reads it in the browser as Dr. Lee and reads the audit log as Ava.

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
- **CI:** each run uploads `playwright-report/`, `test-results/` and `results/` as the `e2e-smoke` (pull requests) or
  `e2e-full` artifact, whatever the outcome, and the job summary lists the failed and flaky tests.

Traces, videos and screenshots contain what the browser saw and sent, including the persona's password typed into the
login form. In CI and locally that password is generated for the run and dies with it. Against a deployed environment
(#59), keep traces off for the sign-in or treat the artifacts as secret.

## CI

- **`e2e-smoke`** in `.github/workflows/ci.yml`, on every pull request and push to `master`: builds the solution,
  prepares the tests (`.github/actions/prepare-e2e`: pnpm, Node.js, `pnpm install --frozen-lockfile`, Chromium with its
  system dependencies, the development certificate), lints, type-checks and format-checks this project, and runs
  `pnpm test:smoke`.
- **`e2e-full.yml`**, on demand only (Actions → Run workflow): the whole suite with the legacy stack (`E2E_LEGACY=true`).

Both run with `CI=true`: one retry (a test that passes on it is reported as flaky, never as passed), `forbidOnly`, and
the JUnit and JSON results in `results/`. The certificate: `dotnet dev-certs https --trust` puts the development
certificate in the OpenSSL trust folder (`SSL_CERT_DIR`, for .NET) and in every NSS database it finds with `certutil`;
the action creates Chromium's, `~/.pki/nssdb`, first. The browser then trusts the certificate without
`ignoreHTTPSErrors`.

## Supply chain

pnpm with the same settings as `src/Frontend` (`pnpm-workspace.yaml`): a 7-day `minimumReleaseAge`,
`trustPolicy: no-downgrade`, `strictPeerDependencies`, no install scripts (`allowBuilds`), and `pmOnFail: ignore` so the
lockfile stays readable for dependency review. `@playwright/test` is pinned to the exact version `src/Frontend` uses;
CI fails when they differ. Dependabot proposes updates weekly (`.github/dependabot.yml`), the Playwright packages as
their own group. TypeScript is installed as in `src/Frontend`: `typescript` is TypeScript 6 for typescript-eslint and
`@typescript/tsc7` provides the `tsc` of TypeScript 7 (src/Frontend/README.md, "TypeScript 7 and typescript-eslint").
