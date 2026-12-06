# CI/CD Pipeline

**Document type:** Pipeline reference
**Status:** Living document
**Last updated:** 2026-12-06

---

CareBridge uses **GitHub Actions**. All workflow definitions live in [`.github/workflows/`](../../.github/workflows/).
This page describes what exists today and what the v2 rewrite adds. The earlier version of this page described a
planned AKS and Helm pipeline with `develop` and `main` branches that was never built (finding F15 in the
[rewrite plan](../v2/rewrite-plan.md)); v2 targets Azure Container Apps instead
([ADR-017](../decisions/017-azure-container-apps-hosting.md)), with a deploy workflow that is provided as a reference and
is not run against Azure by this project ([deploy workflow](#deploy-workflow)).

## What runs today

| Workflow | Trigger | Purpose | Issue |
|---|---|---|---|
| [`ci.yml`](../../.github/workflows/ci.yml) | Every pull request, every push to `master`, manual dispatch | Build, format, migration bundles and all backend test suites; the v2 SPA's lint, tests with coverage gates and build; the Playwright E2E smoke tests; test and coverage summaries; release configuration check; Azure Bicep drift check; Kubernetes chart drift check | [#44](https://github.com/artemsemdev/CareBridge/issues/44), [#46](https://github.com/artemsemdev/CareBridge/issues/46), [#55](https://github.com/artemsemdev/CareBridge/issues/55), [#56](https://github.com/artemsemdev/CareBridge/issues/56), [#57](https://github.com/artemsemdev/CareBridge/issues/57) |
| [`images.yml`](../../.github/workflows/images.yml) | Every pull request, every push to `master`, manual dispatch | Container images with SDK container publishing (chiseled, non-root, linux/amd64): size, user and label gates, a smoke test on a read-only root filesystem, Trivy image scan, SPDX SBOM. On `master`: push to GHCR with build provenance and SBOM attestations ([container images](container-images.md)) | [#58](https://github.com/artemsemdev/CareBridge/issues/58) |
| [`deploy.yml`](../../.github/workflows/deploy.yml) | Every push to `master` (→ `dev`), manual dispatch (`dev` or `demo`); no scheduled runs | Continuous deployment to Azure Container Apps: GitHub OIDC sign-in, migration jobs, `aspire deploy`, health probes, Playwright `@smoke` against the environment, automatic rollback. Skipped (green) until the Azure repository variables exist ([Deploy workflow](#deploy-workflow)) | [#59](https://github.com/artemsemdev/CareBridge/issues/59) |
| [`kubernetes.yml`](../../.github/workflows/kubernetes.yml) | Pull requests that change `deploy/kubernetes/**`, `src/AppHost/**`, `infra/keycloak/**`, its scripts or the workflow; manual dispatch (no scheduled runs) | `kind-smoke`: builds the chart's images from source, installs the AppHost-generated Helm chart and its dependencies on a kind cluster, and runs the Playwright `@smoke` tests against the BFF in it ([Kubernetes workflow](#kubernetes-workflow)). Not a required check. | [#116](https://github.com/artemsemdev/CareBridge/issues/116) |
| [`e2e-full.yml`](../../.github/workflows/e2e-full.yml) | Manual dispatch only (no scheduled runs) | `e2e-full`: the whole Playwright suite in `tests/e2e`, the five core journeys included, against the whole AppHost, before each release; the flaky tests and the run's flake rate in the job summary; report and failure artifacts as `e2e-full` ([E2E tests](#end-to-end-tests)) | [#56](https://github.com/artemsemdev/CareBridge/issues/56) |
| [`performance.yml`](../../.github/workflows/performance.yml) | Manual dispatch; pull requests that change `tests/performance/**`, its AppHost runner or the workflow (no scheduled runs) | `performance`: the k6 scenarios in `tests/performance` against the whole AppHost on the runner; a missed budget ([quality attributes](../architecture/05-quality-attributes.md#performance-budgets)) fails the run; the budget table in the job summary; k6's summary, server spans, a probe trace and the AppHost logs as an artifact for 90 days. Not a required check. | [#91](https://github.com/artemsemdev/CareBridge/issues/91) |
| [`mutation.yml`](../../.github/workflows/mutation.yml) | Manual dispatch (before each release); pull requests that change the mutation set-up; no scheduled runs | Mutation testing: Stryker.NET on each `*.Domain` project (fails below 60 %), StrykerJS on each feature of `src/features` (trend); HTML reports as `mutation-*` artifacts, the scores and the README badge line in the summary ([test strategy §4.5](../testing/test-strategy.md#45-mutation-testing)) | [#95](https://github.com/artemsemdev/CareBridge/issues/95) |
| [`pr-title.yml`](../../.github/workflows/pr-title.yml) | Pull requests: opened, edited, synchronized, reopened | `pr-title`: the title is a Conventional Commit of at most 92 characters, because it becomes the squash commit subject and the changelog line ([releasing](../developer/releasing.md#ci-checks)) | [#46](https://github.com/artemsemdev/CareBridge/issues/46) |
| [`diagrams.yml`](../../.github/workflows/diagrams.yml) | Pull requests and pushes to `master` that change `docs/diagrams/**`, `docs/images/**`, `skills-lock.json` or the diagram scripts; manual dispatch (no scheduled runs) | `diagrams`: installs the pinned Archify release and verifies the skills against `skills-lock.json`, runs `archify doctor`, validates every diagram source, re-renders it and runs the strict provenance and real-browser gates, fails on a stale render, a render without a source or a missing linked export, and runs the verification's negative tests ([Diagrams workflow](#diagrams-workflow)). Not a required check. | [#101](https://github.com/artemsemdev/CareBridge/issues/101) |
| [`docs-site.yml`](../../.github/workflows/docs-site.yml) | Pull requests and pushes to `master` that change `docs/**`, `zensical.toml`, `scripts/docs/**` or the workflow; manual dispatch (no scheduled runs) | Documentation site: `build` checks every link of `docs/`, builds the site with Zensical in strict mode (a broken internal link or anchor fails); on `master` only, `deploy` publishes it to GitHub Pages at <https://artemsemdev.github.io/CareBridge/>. Pull requests never deploy ([Documentation site](#documentation-site)). Not a required check. | [#108](https://github.com/artemsemdev/CareBridge/issues/108) |
| [`devcontainer.yml`](../../.github/workflows/devcontainer.yml) | Pull requests that change `.devcontainer/**`, `global.json` or `Directory.Packages.props`; manual dispatch (no scheduled runs) | Builds the dev container on linux/amd64 (the Codespaces platform) and runs `dotnet build` and the tests without Docker (`Category!=Integration`, no AppHost smoke test) inside it. Not a required check. | [#47](https://github.com/artemsemdev/CareBridge/issues/47) |
| [`codeql.yml`](../../.github/workflows/codeql.yml) | Every pull request, every push to `master`, manual dispatch (no scheduled runs) | CodeQL code scanning for C#, JavaScript/TypeScript and GitHub Actions ([Security workflows](#security-workflows)) | [#45](https://github.com/artemsemdev/CareBridge/issues/45) |
| [`dependency-review.yml`](../../.github/workflows/dependency-review.yml) | Every pull request | Blocks new dependencies with high or critical vulnerabilities or strong copyleft licenses | [#45](https://github.com/artemsemdev/CareBridge/issues/45) |
| [`gitleaks.yml`](../../.github/workflows/gitleaks.yml) | Every pull request, every push to `master`, manual dispatch | Secret scan of the pull request's commits, or of the full history on `master` | [#45](https://github.com/artemsemdev/CareBridge/issues/45) |
| [`trivy.yml`](../../.github/workflows/trivy.yml) | Every pull request, every push to `master`, manual dispatch (no scheduled runs) | Trivy filesystem scan: vulnerabilities, secrets, misconfigurations | [#45](https://github.com/artemsemdev/CareBridge/issues/45) |
| [`scorecard.yml`](../../.github/workflows/scorecard.yml) | Every push to `master`, branch protection changes, manual dispatch (no scheduled runs) | OpenSSF Scorecard; publishes the README badge | [#45](https://github.com/artemsemdev/CareBridge/issues/45) |
| [`zap.yml`](../../.github/workflows/zap.yml) | Manual dispatch (before a release), pull requests that change `.zap/**`, the workflow, `tests/e2e/scripts/zap-scan.ts` or the BFF's `Security/` middleware; no scheduled runs | `zap-baseline`: authenticated OWASP ZAP baseline scan of the BFF and the SPA against the AppHost ([ZAP baseline scan](#zap-baseline-scan)) | [#93](https://github.com/artemsemdev/CareBridge/issues/93) |

[Dependabot](../../.github/dependabot.yml) opens weekly update pull requests for GitHub Actions (workflows and the
composite actions in `.github/actions/*`), NuGet packages, the npm packages of both SPAs and of the E2E tests (pnpm for the v2 SPA and `tests/e2e`),
the dev container's features and base image, and the documentation site's Python tools (pip, `scripts/docs/requirements.txt`). Updates are grouped (one pull request per ecosystem for minor and patch
updates; NuGet and npm major updates one per package), labeled `dependencies` plus `ecosystem:<name>`, and proposed
only after a 7-day release cooldown (security updates are not delayed). `Verify.XunitV3` is held below 33.0 for
licensing reasons ([how to write tests §3](../testing/how-to-write-tests.md#3-snapshot-tests-verify)). A NuGet update changes
`Directory.Packages.props` and the `packages.lock.json` files: Dependabot's NuGet updater runs
`dotnet restore --force-evaluate` for each project it updates, which rewrites that project's lock file
([NuGet lock files](#nuget-lock-files-and-locked-restores)).

## CI workflow

```mermaid
graph LR
    T[pull request / push to master] --> B[build]
    T --> F[format]
    T --> D[docs]
    T --> M[migration-bundles]
    T --> U[unit-tests]
    T --> A[architecture-tests]
    T --> C[contract-tests]
    T --> X[context-template]
    T --> I[integration-tests]
    T --> RS[resilience-tests]
    T --> S[apphost-smoke]
    T --> E2E[e2e-smoke]
    T --> WEB[web]
    T --> WV[web-visual]
    T --> R[release-config]
    T --> Z[azure-infra]
    T --> K[kubernetes-chart]
    U --> V[coverage]
    A --> V
    C --> V
    I --> V
    RS --> V
    S --> V
    WEB --> WC[web-coverage-comment]
```

All jobs run in parallel on `ubuntu-latest`, except `web-visual` on `ubuntu-24.04-arm`; only `coverage` waits for
the test jobs, and `web-coverage-comment` for `web`. The workflow targets **under 12 minutes** ([test strategy](../testing/test-strategy.md) principle 2). Each
.NET job:

1. checks out the repository without persisting the token (`persist-credentials: false`);
2. runs the shared [`prepare-dotnet`](../../.github/actions/prepare-dotnet/action.yml) composite action: the .NET SDK
   from `global.json`, the NuGet package cache (keyed on `global.json`, the `packages.lock.json` files and the tool
   manifest; only `build` saves it) and, for jobs that build the solution, the Aspire CLI
   ([`scripts/ci/install-aspire-cli.sh`](../../scripts/ci/install-aspire-cli.sh)). Aspire 17 AppHosts resolve DCP and
   the dashboard from the CLI bundle at build time, so the CLI is installed before the build, at the version of
   `Aspire.Hosting.AppHost` in `Directory.Packages.props`;
3. runs its check, as described below.

| Job (required check) | Steps | Timeout |
|---|---|---|
| `build` | `dotnet restore --locked-mode`, `dotnet tool restore`, Release build with `-warnaserror`; uploads `artifacts/openapi/*.json` (the `openapi` artifact) once context APIs exist | 15 min |
| `format` | `dotnet format CareBridge.slnx --verify-no-changes`; on failure a `format-report` artifact and a hint in the job summary | 10 min |
| `docs` (not required yet) | No .NET: Python's standard library only. `scripts/docs/check-links.py --self-test`, then `scripts/docs/check-links.py`: every relative link and `#anchor` in the repository's Markdown resolves, offline (links with a scheme are not fetched); then `scripts/docs/generate-contract-docs.py --check`: the generated endpoint and event tables of the [service catalog](../architecture/service-catalog.md) and the [API and event contracts](../architecture/api-and-event-contracts.md) match `contracts/` and the AppHost (#106) | 5 min |
| `migration-bundles` | `scripts/build-migration-bundles.sh` with `BUNDLE_RUNTIME=linux-x64` for every context with migrations (none until M3) and for `tests/Data.Sample/Data.Sample.Persistence`; uploads context bundles as `migration-bundles` | 15 min |
| `unit-tests` | `scripts/ci/run-tests.sh unit`: every test project except the dedicated suites, `Category!=Integration` | 15 min |
| `architecture-tests` | `scripts/ci/run-tests.sh architecture`, then `scripts/ci/check-architecture-skips.sh` ([skip policy](../testing/test-strategy.md#44-the-pr-gate-today-and-skipped-tests)) | 15 min |
| `contract-tests` | `scripts/ci/run-tests.sh contract` (`tests/Contracts.Tests`) | 15 min |
| `context-template` | `scripts/ci/verify-context-template.sh`: generates a context from `templates/carebridge-context` into a throwaway copy of the repository, then in that copy builds it with `-warnaserror`, checks its formatting, runs its tests with `CAREBRIDGE_REQUIRE_DOCKER=true`, the architecture tests with the skip policy and the contract tests ([solution structure §4](../developer/solution-structure.md#4-scaffolding-a-context)) | 20 min |
| `azure-infra` | `scripts/ci/verify-azure-infra.sh`: regenerates the Azure Bicep with `aspire publish --environment dev` into a temporary folder, fails with a diff if it differs from the committed `infra/azure`, then runs `bicep build` and `bicep lint` with the pinned, checksum-verified Bicep CLI and scans every module, compiled to ARM, with the pinned Trivy's Azure checks (exceptions in `.trivyignore.yaml`); then ShellCheck and the tests of the deploy and teardown scripts against a fake Azure CLI (`scripts/azure/tests/cd-scripts.test.sh`, [testing the deployment scripts](#testing-the-deployment-scripts)); then `scripts/ci/verify-entra-setup.ps1`: PSScriptAnalyzer, `-PlanOnly` and input validation, and the fake Microsoft Graph test of `infra/entra/setup-entra.ps1`. No Azure credentials; the templates and scripts are a reference that this project does not deploy ([how it is verified locally](azure.md#how-it-is-verified-locally)) | 15 min |
| `kubernetes-chart` (not required yet) | `scripts/ci/verify-kubernetes-manifests.sh`: regenerates the Helm chart with `aspire publish` and `AppHost__PublishTarget=Kubernetes` into a temporary folder, fails with a diff if it differs from the committed `deploy/kubernetes/chart`, runs `helm lint --strict`, renders the chart with the kind deployment's values and validates it and the kind manifests with `kubeconform -strict` against the Kubernetes 1.37 schemas (Helm and kubeconform pinned and checksum-verified by `scripts/ci/kubernetes-tools.sh`); then ShellCheck on the Kubernetes scripts. No cluster ([Kubernetes](kubernetes.md#drift-check)) | 15 min |
| `integration-tests` | `scripts/ci/run-tests.sh integration`: `Category=Integration` tests and `*.Integration.Tests` projects, with Docker and `CAREBRIDGE_REQUIRE_DOCKER=true` | 20 min |
| `resilience-tests` (not required yet) | `scripts/ci/run-tests.sh resilience`: the resilience and chaos scenarios of `tests/Resilience.Tests` (#92: broker outage, PostgreSQL restart, poison message and dead-letter replay), with Docker and `CAREBRIDGE_REQUIRE_DOCKER=true`; builds only that project ([test strategy](../testing/test-strategy.md), row 15) | 20 min |
| `apphost-smoke` | `scripts/ci/run-tests.sh apphost` (`tests/CareBridge.AppHost.Tests`), with Docker and `CAREBRIDGE_REQUIRE_DOCKER=true` | 25 min |
| `e2e-smoke` | The Playwright `@smoke` tests of `tests/e2e` (#56): the Release build, the shared [`prepare-e2e`](../../.github/actions/prepare-e2e/action.yml) composite action (pnpm and Node.js, a check that `@playwright/test` matches `src/Frontend`, `pnpm install --frozen-lockfile`, `playwright install --with-deps chromium`, and the development certificate trusted by .NET and by Chromium's NSS database), `pnpm lint`, `pnpm typecheck` and `pnpm format:check`, then `pnpm test:smoke`: the global setup starts the AppHost, every persona signs in through Keycloak, and every visited page gets an axe scan. Writes the summary (`tests/e2e/scripts/summary.ts`) and always uploads the `e2e-smoke` artifact ([E2E tests](#end-to-end-tests)). Not in the ruleset yet | 30 min |
| `web` | In `src/Frontend` (the v2 SPA, #51): `pnpm/action-setup` (the pnpm version from `packageManager`), `actions/setup-node` with the pnpm store cache, `pnpm install --frozen-lockfile`, then `pnpm lint` (zero warnings), `pnpm typecheck` (TypeScript 7), `pnpm format:check`, `pnpm test:coverage` (Vitest with the coverage gates, #55; writes the coverage summary and uploads `web-coverage`), `playwright install --with-deps chromium` and `pnpm test:storybook` (every story as an interaction and axe test in Chromium, light and dark, #52), `pnpm build`, and a check that the build left the committed TanStack Router route tree (`src/routeTree.gen.ts`, #54) unchanged | 10 min |
| `web-visual` | On an arm64 runner (`ubuntu-24.04-arm`), in `src/Frontend`: the same setup and install as `web`, `pnpm build-storybook` (uploaded as `storybook-static`), then `pnpm test:visual`: Playwright screenshots of the stories tagged `visual`, light and dark, compared with the committed baselines in the official Playwright container (`linux/arm64`, the platform of the baselines, #52). On failure it uploads `visual-test-report` (HTML report, expected, actual and diff images) and `visual-baselines` (the screenshots of the run, written as baselines, for an intended change; [src/Frontend/README.md](../../src/Frontend/README.md#visual-regression-tests)) | 10 min |
| `release-config` | Validates `release-please-config.json` and `.release-please-manifest.json` against the schemas of the pinned release-please, then runs `scripts/release.sh release-pr --dry-run --preview-ref HEAD` and writes the next version and changelog entry to the job summary ([releasing](../developer/releasing.md#ci-checks)) | 10 min |
| `coverage` | Downloads the test results, merges coverage with ReportGenerator, writes the summary, uploads `coverage-report` and fails when a `*.Domain` project is below 80 % line coverage (`scripts/ci/domain-coverage-gate.py`, [test strategy §4.2](../testing/test-strategy.md#42-coverage-and-mutation-targets)) | 10 min |
| `web-coverage-comment` (not required) | On pull requests from branches of this repository: posts the `web` coverage summary as a pull request comment, or updates the one it posted before ([Test results and coverage](#test-results-and-coverage)) | 5 min |

### End-to-end tests

The Playwright tests of [`tests/e2e`](../../tests/e2e/README.md) (#56, test strategy layer 12) run in two places:

- **`e2e-smoke`** (`ci.yml`, every pull request and push to `master`): the `@smoke` tests, which sign each persona in
  through the real Keycloak login page and check the navigation, a 403 screen, sign-out and a deep link, and the
  intake journey (#90: a case taken in through the form opens with its care plan activated). The suite's
  global setup starts the AppHost from the Release build with throwaway containers and
  passwords generated for the run, and stops it afterwards. The 3-minute budget of the test strategy applies to the
  tests; the job also builds the solution and pulls the container images.
- **`e2e-full`** (`e2e-full.yml`, on demand and before each release): every test, the five core journeys of #90
  included, against the same AppHost. Its flake rate over two weeks of runs must stay under 2 %
  ([tests/e2e README, "Flake rate"](../../tests/e2e/README.md#flake-rate)).

Both retry a failed test once (`CI=true`): a test that passes on the retry counts as flaky, never as passed, and the
job summary lists it. Whatever the outcome, the job uploads one artifact (`e2e-smoke` or `e2e-full`, 14 days) with
`playwright-report/` (the HTML report), `test-results/` (a trace, a video and a screenshot per failed attempt) and
`results/` (JUnit and JSON results, the `dotnet run` output and the Aspire log of the run with every resource's output,
secrets masked). The browser trusts the ASP.NET Core development certificate as a developer's does: `prepare-e2e`
creates Chromium's NSS database (`~/.pki/nssdb`) before `dotnet dev-certs https --trust`, which adds the certificate to
it and to the OpenSSL trust folder (`SSL_CERT_DIR`) that .NET uses. Both jobs need only `contents: read`.

### Test results and coverage

- Every test job writes TRX files and Cobertura coverage (coverlet collector, [`coverage.runsettings`](../../coverage.runsettings))
  to `artifacts/test-results/<suite>/`, uploads them as `test-results-<suite>`, and writes a Markdown summary to the
  job summary with [`scripts/ci/trx-summary.py`](../../scripts/ci/trx-summary.py): counts per test project, failure
  messages and skipped tests with their reasons.
- The `coverage` job merges the coverage of all test jobs into `MarkdownSummaryGithub` (job summary), Cobertura and
  HTML (`coverage-report` artifact).
- The `web` job runs the SPA's Vitest suite with V8 coverage (`pnpm test:coverage`). Vitest fails the step when line
  coverage is below a gate (70 % in `src/features`, 60 % in all of `src`; `src/Frontend/coverage-thresholds.ts`).
  [`scripts/coverage-summary.ts`](../../src/Frontend/scripts/coverage-summary.ts) turns `coverage-summary.json` into
  a Markdown table for the job summary, which also says when a gate matches no files yet (`src/features` until M3).
  The reports, HTML included, are uploaded as `web-coverage`.
- None of this needs a token permission, so pull requests from forks get the same summaries.
- On pull requests from branches of this repository, `web-coverage-comment` also posts the `web` coverage summary as
  a comment, marked with `<!-- carebridge-web-coverage -->`, and edits that comment on later pushes instead of adding
  new ones. It is the only job with a write permission (`pull-requests: write`), and it checks out nothing and runs
  no code from the pull request: it downloads the summary and calls the GitHub API with `gh`. Pull requests from forks
  and from Dependabot get a read-only token, so the job is skipped for them; the same table is in the `web` job
  summary.

### Security posture

- **Least privilege.** The workflow sets `permissions: contents: read` at the top level. Only `web-coverage-comment`
  asks for more, `pull-requests: write` to post the coverage comment, and it runs no code from the pull request.
- **Pinned actions.** Every action is pinned to a full commit SHA with a `# vX.Y.Z` comment; Dependabot updates both.
- **Pinned NuGet packages.** Every restore in CI is locked to the committed `packages.lock.json` files, transitive
  packages and content hashes included ([NuGet lock files](#nuget-lock-files-and-locked-restores)).
- **No secrets.** CI uses no repository secrets. Test credentials are generated per run
  ([how to write tests §2](../testing/how-to-write-tests.md#2-the-test-harness-carebridgebuildingblockstesting)).
- **Superseded runs.** A new push to a pull request cancels the older run; runs on `master` always complete.
- Security scanning runs in separate workflows, described in [Security workflows](#security-workflows).

### NuGet lock files and locked restores

Central package management pins the direct package versions in `Directory.Packages.props`. The transitive graph is
pinned by the NuGet lock files (#172): `RestorePackagesWithLockFile` in
[`Directory.Build.props`](../../Directory.Build.props) gives every project under the repository root a committed
`packages.lock.json` with the resolved version and the content hash of every package, transitive ones included.

- **Locked mode in CI.** `Directory.Build.props` sets `RestoreLockedMode` when `CI` or `GITHUB_ACTIONS` is `true`,
  so every restore on a runner, explicit or implicit (`dotnet build`, `dotnet test`, `dotnet format`, the CodeQL
  build, the dev container), installs exactly what the lock files record and verifies each package against its hash.
  A lock file that does not match its project fails the restore with NU1004; a package whose content differs from the
  recorded hash fails with NU1403. The explicit restores (`ci.yml`, `scripts/build-migration-bundles.sh`,
  `.devcontainer/post-create.sh`) also pass `--locked-mode`, which OpenSSF Scorecard's Pinned-Dependencies check
  recognizes as a pinned `dotnet restore`. Locally, restores are not locked and update the lock files, which are
  committed with the change ([CONTRIBUTING.md](../../CONTRIBUTING.md#adding-or-updating-a-nuget-package)).
- **Runtime-specific restores.** A migration bundle is built for a runtime (`BUNDLE_RUNTIME`, or the machine's
  runtime), and a lock file only accepts the runtimes it was written for. The projects a bundle can contain
  (`src/Contexts`, `src/BuildingBlocks`, `src/ServiceDefaults`, `tests/Data.Sample/Data.Sample.Persistence`)
  therefore declare `RuntimeIdentifiers` from `CareBridgeBundleRuntimeIdentifiers` (linux-x64, linux-arm64,
  osx-arm64, osx-x64, win-x64, win-arm64), and their lock files have one section per runtime. The bundle script
  restores with `-p:RuntimeIdentifier=<runtime>` rather than `--runtime`, which would replace that list. These
  projects also turn off the download of the other runtimes' runtime packs (`EnableRuntimePackDownload`) and, outside
  a runtime-specific restore, apphost packs (`EnableAppHostPackDownload`), so the list costs no downloads on an
  ordinary restore.
- **Cross-platform.** The lock files are byte-identical whether they are written on macOS arm64, Linux arm64 or
  Linux x64; no project references a package conditionally on the platform. Keep it that way: a platform-conditional
  package reference would make the lock files differ per operating system and break the locked restore on the
  others.
- **Context template.** `templates/carebridge-context` ships no lock files; a new context gets them from its first
  `dotnet restore` (template README). The `context-template` job restores the generated projects, and
  `tests/Architecture.Tests` and `tests/Contracts.Tests`, whose wildcard project references pick the context up,
  without locked mode, in its throwaway copy of the repository. It then checks that no other lock file changed and
  builds everything with a locked restore. This is the repository's only `dotnet restore` without `--locked-mode`.
- **Cache key.** The NuGet package cache of [`prepare-dotnet`](../../.github/actions/prepare-dotnet/action.yml) is
  keyed on the lock files, `global.json` and the tool manifest. The local tools (`dotnet tool restore`,
  `.config/dotnet-tools.json`) are not covered by the lock files; their versions are pinned in the manifest.
- **Dependabot.** The NuGet updater edits `Directory.Packages.props` and runs `dotnet restore --force-evaluate` for
  each project it updates, which rewrites the lock file even in locked mode. If a Dependabot pull request fails with
  NU1004 for a project the updater did not touch, run `dotnet restore CareBridge.slnx` on its branch and push the lock
  files.

### Required checks

The `master` ruleset ([#33](https://github.com/artemsemdev/CareBridge/issues/33)) requires `build`, `format`,
`migration-bundles`, `unit-tests`, `architecture-tests`, `contract-tests`, `integration-tests`, `apphost-smoke`,
`context-template`, `azure-infra`, `coverage`, `web`, `web-visual`, `e2e-smoke`, `release-config` and `pr-title` from these
workflows, `images` from `images.yml`, plus `dependency-review`, `gitleaks` and `trivy-fs`
([Security workflows](#security-workflows)); CodeQL gates through the ruleset's code scanning rule. `images` is the one
stable check of the images workflow: it fails unless every `image (<name>)` job passed, so adding an image does not
change the ruleset ([container images](container-images.md#the-images-workflow)). `web-coverage-comment` only reports
and is not required; `resilience-tests` and `kubernetes-chart` run on every pull request but are not in the ruleset yet.
The workflow has no path filters, so every pull request reports every required check. How to reproduce each check
locally: [CONTRIBUTING.md](../../CONTRIBUTING.md#continuous-integration).

## Deploy workflow

[`deploy.yml`](../../.github/workflows/deploy.yml) (#59) deploys the AppHost to Azure Container Apps
([ADR-017](../decisions/017-azure-container-apps-hosting.md), [Azure landing zone](azure.md)). **It is a reference
and does not deploy anything in this repository:** CareBridge is never deployed to Azure, the repository's Azure
variables are not set, and so every run skips the deployment ([inert until Azure is configured](#inert-until-azure-is-configured)).
The workflow is here for anyone who applies it in their own fork or copy. Its scripts are verified locally and on every
pull request ([what is verified locally](#what-is-verified-locally-and-what-is-out-of-scope)).

### Triggers and environments

| Trigger | Environment | Approval |
|---|---|---|
| Push to `master` (every merged pull request) | `dev` | none |
| Manual dispatch, `environment: dev` | `dev` | none |
| Manual dispatch, `environment: demo` | `demo` | a required reviewer of the GitHub Environment `demo`; the commit must already have a successful `deploy (dev)` job ([test strategy §4.1](../testing/test-strategy.md#41-gates)) |

There is no `schedule:` trigger. Each environment is a **GitHub Environment** of the same name. The reviewer rule of
`demo` is configured in the repository settings (Settings → Environments → `demo` → Required reviewers), not in the
workflow; it pauses the `deploy (demo)` job until a reviewer approves. Limit both environments to `master` there too
(Deployment branches and tags → Selected branches → `master`). Deployments of one environment never overlap
(`concurrency: deploy-<env>`, no cancellation): a newer run waits for the running one.

### Inert until Azure is configured

The first job, `config`, checks the **repository variables** `AZURE_CLIENT_ID`, `AZURE_TENANT_ID` and
`AZURE_SUBSCRIPTION_ID`. If one is missing, it writes "Azure not configured, deploy skipped" to the job summary and the
`deploy` job is skipped, not failed: a push to `master` stays green. That is the permanent state of this repository;
the variables are set only in a fork or copy that deploys to its own subscription. They are repository variables, not
environment variables, because `config` runs outside any environment; entering `demo` just to find out that nothing is
configured would ask for an approval first.

### Steps

```mermaid
graph TD
    C[config: environment, Azure variables, demo gate] --> L[azure/login with OIDC]
    L --> R[revisions.sh capture: what serves traffic now]
    R --> MJ["deploy.sh --migration-jobs<br/>aspire do deploy-&lt;migrator&gt;"]
    MJ --> RJ[run-migration-jobs.sh: start each job, wait for Succeeded]
    RJ --> D["deploy.sh: aspire deploy<br/>a new revision of every app"]
    D --> A[revisions.sh activate: traffic to the latest revisions]
    A --> H[revisions.sh wait-healthy]
    H --> S["post-deploy-smoke.sh<br/>/health/live, /health/ready, Playwright @smoke"]
    S -->|passed| T[revisions.sh retire: deactivate the older revisions]
    D -.->|a failure from here on| RB[revisions.sh rollback; the run fails]
    A -.-> RB
    H -.-> RB
    S -.-> RB
```

The workflow only calls scripts in [`scripts/azure`](../../scripts/azure). Each has a `--dry-run` mode and runs the
Azure CLI named in `AZ` (default `az`), so it can be exercised against a fake.

| Step | Script | What it does |
|---|---|---|
| Sign in | `azure/login` | OpenID Connect: the job's GitHub token is exchanged for an Entra token of the deployment identity. Client, tenant and subscription IDs come from `vars`, never from secrets |
| Record the revisions | `revisions.sh capture` | For every container app, the revisions that receive traffic and their weights (`latest` resolved to the revision's name), into `artifacts/deploy/previous-revisions.tsv`, uploaded with the run. Empty on an environment's first deployment |
| Deploy the migration jobs | `deploy.sh <env> --migration-jobs` | `aspire do deploy-<migrator>` for each migrator: its identity, roles and image, the job itself, and the shared infrastructure they need. No app changes |
| Run the migration jobs | `run-migration-jobs.sh <rg>` | `az containerapp job start` for each job, then polls the execution until `Succeeded`. `Failed`, `Stopped`, `Degraded` or the 15-minute timeout fails the run **before any app has a new revision** |
| Deploy | `deploy.sh <env>` | `aspire deploy`: every Bicep module, the images, and a new revision of every app |
| Send traffic to the new revisions | `revisions.sh activate` | `az containerapp ingress traffic set --revision-weight latest=100` for every app with ingress, so the switch does not depend on how ARM treats traffic on a redeployment |
| Wait until healthy | `revisions.sh wait-healthy` | Each app's latest revision is `Provisioned` and `Healthy` (the platform's own probes) within 10 minutes |
| Health probes and smoke tests | `post-deploy-smoke.sh <rg> <bff-url>` | `GET /health/live` and `/health/ready` through the public ingress, then `pnpm test:smoke` in `tests/e2e` with `E2E_BASE_URL` set to the BFF and `E2E_IDENTITY_PROVIDER=entra`: every persona signs in through Entra External ID with its password from the environment's Key Vault (masked in the log, passed to Playwright through the environment only) |
| Roll back (on failure) | `revisions.sh rollback` | See [Rollback](#rollback) |
| Retire (on success) | `revisions.sh retire` | Deactivates every revision except each app's latest |

The job summary shows the environment, commit, resource group, BFF URL and result, the migration jobs and, when the
smoke tests ran, their results. The artifact `deploy-<env>` holds the recorded revisions, the Playwright report, the
traces and videos of failed tests and the JUnit and JSON results (14 days). The job's environment URL is the BFF's.

**Settings.** `deploy.sh` turns the variables into the AppHost's configuration: `AZURE_SUBSCRIPTION_ID`,
`AZURE_LOCATION` and `AZURE_RESOURCE_GROUP` into `Azure__*`, the `CAREBRIDGE_*` values into `Parameters__*`
([parameters](azure.md#parameters-and-settings)). None of them is a secret (#60): the BFF's client secret and the
persona passwords live in the environment's Key Vault.

**Migrations before activation.** The migrators are published as manually triggered Container Apps jobs
(`PublishAsMigrationJob` in `src/AppHost/CareBridge.Hosting`: one replica, no retry, 15-minute replica timeout). A job
runs the context's **migrator image** (`carebridge-<context>-migrator`, the migration worker of #38), not a bare EF Core
bundle, so the Wolverine tables are created as well ([messaging](../developer/messaging.md)). `WaitForCompletion` has
no meaning in Azure, so the workflow does the ordering: jobs first, then `aspire deploy`. Migrations must stay backward
compatible (expand now, contract in a later release), because a rollback runs the previous revisions on the migrated
schema; migrations are never rolled back.

**Images.** `aspire deploy` builds the images in the deploy job, with the same SDK container publishing settings as
`images.yml`, and pushes them to the environment's registry. The attested GHCR images of `images.yml` are not promoted
yet; [container images](container-images.md#azure-container-registry-59) explains why and what promotion needs.

### Rollback

The apps run in **multiple-revision mode** (`PublishWithRevisionRollback`, `activeRevisionsMode: 'Multiple'` in the
Bicep): a deployment sends all traffic to the new revision, but the previous one stays active until the new one has
passed. If any step from `aspire deploy` on fails (the deployment, the switch, the health wait, the probes or the smoke
tests), the rollback step:

1. reactivates every revision recorded before the deployment (`az containerapp revision activate`);
2. gives them their traffic back with the recorded weights (`az containerapp ingress traffic set --revision-weight
   <revision>=<weight> ...`), for apps with ingress;
3. deactivates the app's new revision (`az containerapp revision deactivate`), unless it is one of the recorded ones;
4. warns about apps that did not exist before the deployment (nothing to go back to) and leaves them as they are.

The run then fails, and the job summary lists the revisions it went back to. A failed migration job stops the run
earlier, with no app changed, so there is nothing to roll back. After a successful run, `retire` deactivates the older
revisions; an inactive revision costs nothing.

Rolling back by hand after a run that passed (with the run's capture file, or without it), and what to check
afterwards, is the [deployment rollback runbook](../runbooks/deployment-rollback.md).

### One-time setup

For a fork or copy that deploys to its own subscription; this repository does none of it. In order:

1. **Deployment identity.** An app registration (or a user-assigned managed identity) in the subscription's tenant,
   with **Owner** on the subscription (or Contributor + User Access Administrator): `aspire deploy` creates the
   resource group and the role assignments of the managed identities.
2. **Federated credentials, one per environment** (Entra admin center → App registrations → the app → Certificates &
   secrets → Federated credentials → "GitHub Actions deploying Azure resources", or `az ad app federated-credential
   create`): issuer `https://token.actions.githubusercontent.com`, audience `api://AzureADTokenExchange`, entity type
   *Environment*, and the subjects

   ```text
   repo:artemsemdev/CareBridge:environment:dev
   repo:artemsemdev/CareBridge:environment:demo
   ```

   The deploy job runs in a GitHub Environment, so the token's subject names the environment, not the branch. No
   client secret or certificate is ever created.
3. **GitHub Environments** `dev` and `demo` (Settings → Environments), both limited to `master`; `demo` with required
   reviewers.
4. **Repository variables** (Settings → Secrets and variables → Actions → Variables), none of them secret:
   `AZURE_CLIENT_ID` (the deployment identity's client ID), `AZURE_TENANT_ID` and `AZURE_SUBSCRIPTION_ID`. Setting
   these three turns the workflow on. Optional: `AZURE_LOCATION`, `AZURE_RESOURCE_GROUP` (default `cb-<env>-rg`).
5. **Environment variables** of `dev` and of `demo` (each environment has its own Entra apps and Key Vault):
   `CAREBRIDGE_BFF_OIDC_AUTHORITY`, `CAREBRIDGE_BFF_OIDC_CLIENT_ID`, `CAREBRIDGE_ENTRA_TENANT_ID` and one
   `CAREBRIDGE_<CONTEXT>_API_CLIENT_ID` per context API, today `CAREBRIDGE_CARE_MANAGEMENT_API_CLIENT_ID` (printed by
   `setup-entra.ps1`), `CAREBRIDGE_POSTGRES_ADMIN_GROUP_OBJECT_ID`, `CAREBRIDGE_POSTGRES_ADMIN_GROUP_NAME`, and
   optionally `CAREBRIDGE_BUDGET_MONTHLY_USD`, `CAREBRIDGE_ALERT_EMAIL` (SLO and budget alerts, #96, #97) and
   `CAREBRIDGE_POSTGRES_AUTO_STOP` (#97). The `Spin up` workflow reads the same variables. An environment variable with the
   name of a repository variable overrides it in the deploy job, for example another `AZURE_SUBSCRIPTION_ID` for
   `demo`.
6. **Key Vault access for the smoke tests:** the deployment identity needs **Key Vault Secrets User** on each
   environment's vault to read the persona passwords; Owner on the subscription does not include data-plane access.
   `az role assignment create --assignee <client ID> --role "Key Vault Secrets User" --scope <vault resource ID>`.
7. **First deployment of each environment**, in this order (#60,
   [Identity and Access](../architecture/identity.md#first-deployment-of-an-environment)):
   1. `scripts/azure/deploy.sh <env> --key-vault-only`, locally with `az login`: the resource group and the Key Vault;
   2. `pwsh infra/entra/setup-entra.ps1 -TenantId <external tenant> -Environment <env> -SubscriptionId ... -KeyVaultName
      ...`: the Entra apps, the personas, the BFF's client secret and the persona passwords in the vault. Set the
      printed values as the environment's variables (step 5) and grant step 6;
   3. the full deployment: run the workflow by hand with **`smoke-tests` off** (the health probes still run), because
      the BFF's redirect URIs are not registered yet;
   4. `pwsh infra/entra/setup-entra.ps1 ... -BffUrl https://<the BFF's FQDN>` (the environment URL of that run);
   5. from then on, every push to `master` deploys `dev` with the smoke tests.

### Testing the deployment scripts

[`scripts/azure/tests/cd-scripts.test.sh`](../../scripts/azure/tests/cd-scripts.test.sh) runs the scripts against
[`fake-az`](../../scripts/azure/tests/fake-az), which records every call and answers the read-only queries from files
that each test writes, and against fake `aspire`, `curl` and `pnpm`. It covers the migration jobs (success, failure,
timeout, dry run), the capture (traffic on `latest`, a split, an app without ingress, the first deployment), the
switch, the health wait, the clean-up, the rollback's commands and their order (activate, traffic, deactivate; a
split; an app without ingress; a new app; dry run; a missing capture file), the smoke script (probes, the Key Vault
secret names, the `E2E_*` variables handed to Playwright, masking), `deploy.sh --migration-jobs` and its inputs,
`teardown.sh` (`--dry-run` deletes nothing; without `--yes` or `--confirm` and without a terminal it refuses; a
`--confirm` that is not the resource group stops it before any `az` call; with `--yes` or a matching `--confirm` the
exact delete and purge commands, their order and the subscription on every call; a missing resource group; a custom
resource group; not signed in; invalid arguments), `postgres-power.sh` (start, stop, status, dry run, no resource group)
and `spin-up.sh` (the order of its steps, exit status 3 without the BFF's client secret, `--smoke`, a torn-down
environment, the URL in `GITHUB_OUTPUT`, invalid arguments, #97). The `azure-infra` job runs it after ShellCheck on every pull request:

```bash
shellcheck scripts/azure/*.sh scripts/azure/tests/*
scripts/azure/tests/cd-scripts.test.sh
```

### What is verified locally, and what is out of scope

Verified without Azure, locally and in CI (the full list, with the AppHost publish tests, the Bicep checks and the
Entra script, is in [How it is verified locally](azure.md#how-it-is-verified-locally)):

- actionlint on the workflow; ShellCheck on the scripts; the scripts' logic and their exact `az` and `aspire` calls
  against a fake Azure CLI and a fake Aspire CLI ([above](#testing-the-deployment-scripts)).
- The migrators publish as manual Container Apps jobs and the BFF in multiple-revision mode (the generated Bicep, the
  AppHost publish tests, `bicep build` and lint); the pipeline steps `deploy-bff-migrator` and `deploy-bff` exist
  (`aspire do diagnostics`, which needs no Azure sign-in).
- What a migration job does: the `carebridge-bff-migrator` image migrates an empty PostgreSQL container with only its
  connection string, exits with `0`, and a second run changes nothing (`images.yml`,
  [container images](container-images.md#non-root-and-read-only-root-filesystem)).
- The `@smoke` suite that `post-deploy-smoke.sh` runs passes against the AppHost with every persona signing in through
  Keycloak (`e2e-smoke`); the E2E suite type-checks and lints with the Entra page object.

Out of scope, because this project does not deploy (they need a subscription and an external tenant): the workflow's
OIDC token exchange with the federated credentials, the environment approval and the `config` gate in a configured
repository; `aspire do deploy-<migrator>` and `aspire deploy` against Azure, the time from merge to a deployed `dev`,
and whether the Azure CLI's token from `azure/login` lasts the whole job; `az containerapp job start` and its execution
statuses, `ingress traffic set` and revision activation on real apps, and how ARM treats traffic of a
multiple-revision app on a redeployment; Entra External ID's sign-in pages as the page object expects them and the
personas signing in through them.

## Kubernetes workflow

[`kubernetes.yml`](../../.github/workflows/kubernetes.yml) ([#116](https://github.com/artemsemdev/CareBridge/issues/116))
deploys the Helm chart that the AppHost generates ([Kubernetes](kubernetes.md)) to a throwaway
[kind](https://kind.sigs.k8s.io/) cluster on `ubuntu-latest` and runs the end-to-end `@smoke` tests against it. It runs
on pull requests that change `deploy/kubernetes/**`, `src/AppHost/**`, `infra/keycloak/**`,
`scripts/ci/kind-deploy.sh`, `scripts/ci/kubernetes-tools.sh` or the workflow, and on manual dispatch; never on a
schedule. It is not a required check, because it does not run on every pull request; the chart's drift, lint and
schema checks are the `kubernetes-chart` job of `ci.yml`, which does. The token is read-only and the job needs no
secret: every password is generated during the run.

| Step | What it does | Reproduce locally |
|---|---|---|
| Prepare | `prepare-dotnet` (no Aspire CLI: the AppHost does not run), `prepare-e2e` (pnpm, Chromium, the development certificate trusted by Chromium), `pnpm build` of the SPA, then kind, Helm and kubectl at pinned versions, checked against their SHA-256 (`scripts/ci/kubernetes-tools.sh`) | `(cd src/Frontend && pnpm build)` |
| Cluster | `kind-deploy.sh cluster`: one node, the pinned node image by digest, ports 7100 and 7180 on the loopback interface | `scripts/ci/kind-deploy.sh cluster` |
| Images | `kind-deploy.sh images`: every image of the chart built with `scripts/ci/container-images.sh build` (with its user, size and label checks) and loaded into the node with `kind load`; nothing is pulled from GHCR | `scripts/ci/kind-deploy.sh images` |
| Deploy | `kind-deploy.sh deploy`: generated secrets (masked in the log), PostgreSQL, Keycloak with the realm, the Service Bus emulator and its SQL Server, Mailpit; then `helm upgrade --install --wait` (the migrators as hook Jobs) and the nginx TLS edge in front of the BFF | `scripts/ci/kind-deploy.sh deploy` |
| Smoke tests | `pnpm test:smoke` in `tests/e2e` with `E2E_BASE_URL=https://localhost:7100` and the generated persona passwords | `cd tests/e2e && set -a && . ../../artifacts/kind/e2e.env && set +a && pnpm test:smoke` |
| Evidence | The test summary, then the `kind-smoke` artifact: the Playwright report and failure artifacts, every pod's log, the events and the Helm release status (`kind-deploy.sh logs`), never the generated passwords; finally `kind-deploy.sh delete` | `scripts/ci/kind-deploy.sh logs`, `scripts/ci/kind-deploy.sh delete` |

## Diagrams workflow

[`diagrams.yml`](../../.github/workflows/diagrams.yml) ([#101](https://github.com/artemsemdev/CareBridge/issues/101))
keeps the Archify diagrams-as-code in [`docs/diagrams`](../diagrams/README.md) in sync with their sources. It runs
on pull requests and pushes to `master` that change `docs/diagrams/**`, `docs/images/**`, `skills-lock.json`,
`scripts/diagrams/**`, its own scripts in `scripts/ci` or the workflow, and on manual dispatch. It is not a required
check, because it does not run on every pull request. The token is read-only and the job needs no secret.

| Step | What it proves | Reproduce locally |
|---|---|---|
| Install | `scripts/ci/install-archify.sh` downloads `archify` from the `archify.zip` asset of the pinned GitHub release (checked against the sha256 pinned in the script) and `archify-pr` from the `archify-pr/` folder of the Archify repository at the release's commit (a sparse git fetch by commit SHA), checks each unpacked folder against its `computedHash` in `skills-lock.json` (computed like the `skills` CLI, `scripts/ci/skill-folder-hash.mjs`), and installs them in `.claude/skills`. | `scripts/ci/install-archify.sh` (`--check` verifies an existing installation) |
| Verify | `scripts/ci/verify-diagrams.sh`: `archify doctor`; for every `docs/diagrams/<area>/<name>.<type>.json`, `validate` with `--repo-root .` (every cited path and line range at the pinned commit) at the source's quality profile, `deliver` into a scratch folder, `check --require-provenance` and `browser-check --require-provenance` on that delivery, and a byte comparison with the committed render (and the attached story, if any). A source changed without a regenerated render, or a render edited by hand, fails. So does an HTML file without a source (Code Analysis reports, `*-diagnosis.html`, excepted), a link in the index of `docs/diagrams/README.md` to a missing file (exports included), and a source, render, story or report without an index row. | `scripts/ci/verify-diagrams.sh` |
| Negative tests | `scripts/ci/verify-diagrams.test.sh` breaks a copy of the diagrams in each of those ways and expects each to fail; an unchanged copy and a correctly attached story must pass. | `scripts/ci/verify-diagrams.test.sh` |

The byte comparison works because Archify renders deterministically for a given version; the committed renders
have no provenance sidecar of their own (it records absolute paths and is gitignored). The checkout fetches the full
history (`fetch-depth: 0`), because repository-backed diagrams cite files at a pinned commit on `master` and Archify
reads those bytes from the Git object store. The browser gate uses the Google Chrome of `ubuntu-latest` with
`ARCHIFY_CHROME_NO_SANDBOX=1`: Ubuntu 24.04's AppArmor policy can deny the user namespaces that Chrome's sandbox
needs, and the job only opens the renders it just wrote. Without a browser the gate fails instead of being skipped.
The PNG and WebP exports are not byte-reproducible across machines, so the job checks that every linked export
exists, not its pixels.

## Documentation site

[`docs-site.yml`](../../.github/workflows/docs-site.yml) ([#108](https://github.com/artemsemdev/CareBridge/issues/108))
builds `docs/` into a static site with [Zensical](https://zensical.org/) and publishes it on GitHub Pages at
<https://artemsemdev.github.io/CareBridge/>. Why Zensical, and not Material for MkDocs or Astro Starlight:
[ADR-021](../decisions/021-documentation-site-zensical.md). The site has the same pages as `docs/`, in the navigation
of [`zensical.toml`](../../zensical.toml), search, a light and a dark theme, the mermaid diagrams, and the
interactive Archify diagrams as static pages, previewed in the [gallery](../diagrams/gallery.md).

| Job | When | Permissions | Steps |
|---|---|---|---|
| `build` | Pull requests and pushes to `master` that change `docs/**`, `zensical.toml`, `scripts/docs/**` or the workflow; manual dispatch | `contents: read` | Installs the pinned tools (`pip install --require-hashes -r scripts/docs/requirements.txt`, Python 3.14), runs `scripts/docs/build-site.py --self-test`, then `scripts/docs/build-site.py`. On `master` only, uploads the site as the Pages artifact |
| `deploy` | After `build`, on `master` only (never for a pull request) | `pages: write`, `id-token: write`; environment `github-pages` | `actions/configure-pages` (fails when Pages is not enabled with "GitHub Actions" as its source), `actions/deploy-pages` |

`scripts/docs/build-site.py` does the work, and runs the same way locally:

1. It checks every relative link, image and anchor of `docs/` with the functions of `check-links.py`, that every
   page is in the `nav` of `zensical.toml` and that every Archify render under `docs/diagrams` is linked from the
   gallery.
2. It copies the files of `docs/` that git knows to `artifacts/docs-site/docs` and rewrites the links that only work
   on GitHub: a link to a file outside `docs/` (source code, workflows) points at the file on GitHub at the commit
   being built, a link to a folder of `docs/` points at its README, a page's link to itself at its own anchor. The
   Markdown in `docs/` is not changed.
3. It runs `zensical build --strict` on that copy into `artifacts/docs-site/site`: a link to a page or an anchor that
   does not exist fails the build. Two Markdown extensions make lists render as on GitHub (`mdx_truly_sane_lists` for
   lists nested by two or three spaces, [`scripts/docs/github_lists.py`](../../scripts/docs/github_lists.py) for a
   list right after a paragraph), and the heading anchors are GitHub's.

All actions are pinned to commit SHAs; the tools are pinned by version and sha256 in
[`scripts/docs/requirements.txt`](../../scripts/docs/requirements.txt), compiled with pip-compile from
`requirements.in` and updated by Dependabot. Runs on the same ref queue instead of cancelling each other, except for
pull requests, where a newer push cancels the older run.

To build and look at the site locally (Python 3.14, as in CI):

```bash
python3.14 -m venv artifacts/docs-venv
artifacts/docs-venv/bin/pip install --require-hashes -r scripts/docs/requirements.txt
artifacts/docs-venv/bin/python scripts/docs/build-site.py           # strict build into artifacts/docs-site/site
artifacts/docs-venv/bin/python scripts/docs/build-site.py --serve   # http://localhost:8000/CareBridge/
```

`--serve` serves the staged copy: after editing a page in `docs/`, run it again. Adding a page means adding it to
`nav` in `zensical.toml`; adding an Archify diagram means adding it to the gallery
([diagrams, "Add a diagram"](../diagrams/README.md#add-a-diagram)).

## Releases

Releases are not cut by a workflow. The maintainer runs [`scripts/release.sh`](../../scripts/release.sh)
(release-please) with their own GitHub login, so that the release pull request, the tag and the GitHub release are
authored by the maintainer; CI only validates the configuration (`release-config`) and the pull request titles
(`pr-title`). See [Releasing](../developer/releasing.md).

## Security workflows

Five workflows ([#45](https://github.com/artemsemdev/CareBridge/issues/45)) check the code, the dependencies and the
repository itself, and a sixth, `zap.yml` ([#93](https://github.com/artemsemdev/CareBridge/issues/93)), scans the
running application. They follow the CI conventions: `permissions: contents: read` at the top, a write permission only
on the job that needs it, every action pinned to a full commit SHA, `persist-credentials: false`, a timeout on every
job and superseded pull request runs cancelled. Results go to the job summaries and, for the scanners, to the
**Security tab** (code scanning), where each tool has its own category.

| Workflow | Job (check name) | Gate | Write permission | Results |
|---|---|---|---|---|
| `codeql.yml` | `codeql (csharp)`, `codeql (javascript-typescript)`, `codeql (actions)` | GitHub's `CodeQL` check run fails when a pull request adds alerts at or above the code scanning threshold (Settings → Code security) | `security-events: write` (analyze job) | Security tab, categories `/language:<language>` |
| `dependency-review.yml` | `dependency-review` | Fails on an added dependency with a high or critical vulnerability (runtime or development scope) or a denied license | none | Job summary |
| `gitleaks.yml` | `gitleaks` | Fails on any finding not accepted in `.gitleaks.toml` or `.gitleaksignore` | none | Job summary (redacted) |
| `trivy.yml` | `trivy-fs` | Fails on HIGH or CRITICAL findings not accepted in `.trivyignore.yaml`; vulnerabilities without a fixed version are reported but do not fail | `security-events: write` | Security tab (category `trivy-fs`, every severity), job summary (HIGH and CRITICAL), `trivy-fs` artifact |
| `scorecard.yml` | `scorecard` | Not a gate; fails only when the Scorecard API rejects the results | `security-events: write`, `id-token: write` | Security tab (category `scorecard`), [badge](https://scorecard.dev/viewer/?uri=github.com/artemsemdev/CareBridge), job summary |
| `zap.yml` | `zap-baseline` | Fails on a ZAP alert of medium or higher risk not accepted in `.zap/rules.tsv`, or when no `/api` request of the scan succeeded | none | Job summary, `zap-baseline` artifact (HTML, JSON and Markdown reports, AppHost logs) |

### ZAP baseline scan

`zap.yml` (#93) runs [`tests/e2e/scripts/zap-scan.ts`](../../tests/e2e/scripts/zap-scan.ts) on a standard runner. The
script starts the AppHost as the E2E global setup does, but with `--AppHost:IncludeWeb=false` and
`Bff__Spa__RootPath` pointing at the `pnpm build` output, so the BFF serves the SPA as a deployment does (production
CSP, no Vite dev server). It signs a persona in through Keycloak's form with Playwright (Omar by default; the dispatch
input chooses another), opens every screen of the navigation and a demo case with each tab, and records the same-origin
GET requests. ZAP's `zap-baseline.py` (image pinned by digest) then spiders the BFF and runs its passive rules, with
[`.zap/hooks.py`](../../.zap/hooks.py) adding the session cookie and `X-CSRF: 1` to every request and requesting the
recorded URLs. The cookie reaches the container as an environment variable only. Nothing is attacked: the baseline
scan sends only GET requests (logout and the live hub are excluded).

Run it locally from `tests/e2e` after `dotnet build CareBridge.slnx -c Release` and `pnpm build` in `src/Frontend`:
`E2E_BUILD_CONFIGURATION=Release node scripts/zap-scan.ts` (Docker required; on macOS the container reaches the BFF at
`host.docker.internal`). Results are in `tests/e2e/results/zap`. Findings and the reasons for each accepted rule are in
the [threat model](../security/threat-model.md#7-zap-baseline-scan).

CodeQL runs as **advanced setup** (this workflow). GitHub's CodeQL **default setup** must stay disabled
(Settings → Code security → CodeQL analysis): the two cannot run side by side.

### CodeQL

- **Languages:** `csharp`, `javascript-typescript` (the SPA in `src/Frontend`) and `actions` (the workflows and composite actions), one matrix job each, with the
  `security-extended` query suite.
- **C# build:** `build-mode: manual`. The job runs [`prepare-dotnet`](../../.github/actions/prepare-dotnet/action.yml)
  (the SDK from `global.json`, the NuGet cache and the Aspire CLI, whose bundle the AppHosts need at build time)
  before CodeQL starts tracing, then `dotnet build CareBridge.slnx -c Release --no-incremental
  -p:UseSharedCompilation=false`, so the tracer sees every compilation. JavaScript/TypeScript and Actions need no
  build (`build-mode: none`).
- **Triggers:** pull requests, pushes to `master` and manual dispatch; no schedule. New queries reach unchanged code
  on the next push to `master` or a manual run.
- **Excluded paths:** [`.github/codeql/codeql-config.yml`](../../.github/codeql/codeql-config.yml) excludes
  `docs/diagrams`, the generated Archify diagram pages, which are documentation, not application code, and read no
  untrusted input.

### Dependency review

[`actions/dependency-review-action`](https://github.com/actions/dependency-review-action) compares the dependency
graph of the pull request with its base:

- `fail-on-severity: high` for the `runtime` and `development` scopes: build tooling runs in CI and on developer
  machines too.
- **License deny-list:** GPL, AGPL (all versions) and SSPL-1.0, the strong copyleft licenses whose terms would extend
  to the whole application. Weak copyleft (MPL-2.0, LGPL) is allowed. `deny-licenses` is deprecated upstream in favor
  of an allow-list; if it is removed, switch to `allow-licenses` with the licenses in use today (MIT, Apache-2.0,
  BSD-2-Clause, BSD-3-Clause, ISC, MPL-2.0, BlueOak-1.0.0, CC-BY-4.0, Python-2.0).
- The report goes to the job summary (`comment-summary-in-pr: never`), so the job needs no write permission.
- **Coverage gap: NuGet.** The dependency graph lists the NuGet packages without versions (`>= 0`), because central
  package management keeps the versions in `Directory.Packages.props`. Dependency review therefore cannot see NuGet
  version changes, vulnerabilities or licenses. NuGet vulnerabilities are covered by the Trivy filesystem scan, which
  reads `Directory.Packages.props` and the `packages.lock.json` files, transitive packages included. The OSMF EULA of
  Verify 33 and later, which this repository deliberately avoids by holding `Verify.XunitV3` at 32.0.1 (the last MIT
  release), is enforced by the Dependabot `ignore` rule and by review, not by this check.

### gitleaks

- **Scope:** on a pull request, the commits it adds (`base.sha..head.sha`); on a push to `master` or a manual run,
  the full history. The checkout uses `fetch-depth: 0`.
- **Rules:** [`.gitleaks.toml`](../../.gitleaks.toml) and [`.gitleaksignore`](../../.gitleaksignore), the same as the
  pre-commit hook. Findings are redacted; the job summary lists the rule, file, line, commit and fingerprint.
- **Install:** the gitleaks release archive, pinned by version and SHA-256 as in
  [`.devcontainer/Dockerfile`](../../.devcontainer/Dockerfile) (keep the two in step), instead of
  `gitleaks/gitleaks-action`, whose terms require a license key for organization-owned repositories.
- GitHub secret scanning with push protection runs as well; gitleaks adds the CareBridge rules and the pull request
  gate.

### Trivy

- **Filesystem scan** (`trivy-fs`): `trivy fs .` with [`trivy.yaml`](../../trivy.yaml), which enables the `vuln`,
  `secret` and `misconfig` scanners and loads [`.trivyignore.yaml`](../../.trivyignore.yaml). Today it covers
  `Directory.Packages.props` (the direct NuGet pins), the `packages.lock.json` files (the whole NuGet graph, transitive
  packages included), the dev container Dockerfile, and the Helm chart and kind manifests in `deploy/kubernetes`
  ([Kubernetes](kubernetes.md#security-context)). Run the same scan locally with `trivy fs .` from the repository root.
- **One scan, three reports:** the JSON result is converted to SARIF (every severity, uploaded to the Security tab
  except on pull requests from forks, whose token cannot upload) and to a table of the HIGH and CRITICAL findings,
  which goes to the job summary and fails the job. Both reports are kept as the `trivy-fs` artifact.
- **Accepted findings:** `.trivyignore.yaml` lists each accepted finding with its path and reason. In this scan
  they are two dev container Dockerfile checks (DS-0002, no `USER`; DS-0026, no `HEALTHCHECK`) that do not apply to a
  development container, and KSV-0014 (a writable root filesystem) for the kind smoke test's dependencies
  (`deploy/kubernetes/kind/dependencies.yaml`: Keycloak's development server and SQL Server), which are not part of the
  chart. The chart has no accepted finding. Vulnerabilities are only ever accepted with an `expired_at` date.

#### Trivy pin

In March 2026 the Trivy supply chain was compromised
([CVE-2026-33634, GHSA-69fq-xp46-6x23](https://github.com/advisories/GHSA-69fq-xp46-6x23)): 76 of 77
`aquasecurity/trivy-action` tags and all `aquasecurity/setup-trivy` tags were force-pushed to a credential stealer,
and Trivy v0.69.4 was a malicious release. CareBridge therefore uses **neither action**. The composite action
[`install-trivy`](../../.github/actions/install-trivy/action.yml) downloads the release archive and checks it against
a SHA-256 committed to the repository, so no third-party action code runs, and a re-pointed tag or a replaced asset
fails the checksum.

The pinned release is **v0.76.2** (released 2026-11-05):

- It is outside every affected range: the compromise affected only v0.69.4 (and the Docker Hub images 0.69.5 and
  0.69.6). The advisory's "safe" versions v0.69.2 and v0.69.3 were not chosen because later advisories affect them:
  [GHSA-q3fv-x8vg-qqm4](https://github.com/advisories/GHSA-q3fv-x8vg-qqm4) (fixed in 0.71.0),
  [GHSA-mcj4-mphf-j9ff](https://github.com/advisories/GHSA-mcj4-mphf-j9ff) (0.71.1) and
  [GHSA-8rc5-4fr6-64pw](https://github.com/advisories/GHSA-8rc5-4fr6-64pw) (0.72.0).
- Its GitHub release is immutable. The SHA-256 of `trivy_0.76.2_Linux-64bit.tar.gz`
  (`bc0fc726e017b8927a62b2d3531d7a84ee01769daf5c99ed866dced54089fdbf`) matches the asset digest reported by the
  GitHub API and the release's `trivy_0.76.2_checksums.txt`, and the archive's Sigstore bundle verifies against
  `https://github.com/aquasecurity/trivy/.github/workflows/reusable-release.yaml@refs/tags/v0.76.2` (signed
  2026-11-05, source commit `3f6334d2`, the commit the `v0.76.2` tag points to).

To update the pin (Dependabot cannot):

1. Pick an immutable release that no advisory affects: `gh api /advisories/GHSA-69fq-xp46-6x23` and
   `gh api "/advisories?affects=github.com/aquasecurity/trivy"`.
2. Compare the archive's SHA-256 with `trivy_<version>_checksums.txt` and with the asset `digest` from
   `gh api repos/aquasecurity/trivy/releases/tags/v<version>`.
3. Verify the archive's `.sigstore.json` bundle (`cosign verify-blob`, or
   `sigstore verify github --repository aquasecurity/trivy --ref refs/tags/v<version>`).
4. Change the version and the checksum in `install-trivy` together.

If `aquasecurity/trivy-action` is ever used instead, pin it to the full SHA of a release published after the
incident; v0.35.0, the first safe release, is `57a97c7e7821a5776cebc9bb87c984fa69cba8f1`.

#### Image scanning

[`images.yml`](../../.github/workflows/images.yml) ([#58](https://github.com/artemsemdev/CareBridge/issues/58)) scans
every image it builds, after the smoke test and before anything is published, with the composite action
[`trivy-image-scan`](../../.github/actions/trivy-image-scan/action.yml) and the same pinned Trivy binary:

```yaml
- uses: ./.github/actions/trivy-image-scan
  with:
    image: ${{ steps.build.outputs.image }}
    category: trivy-image-<name>
    fail-severity: CRITICAL
```

It scans for vulnerabilities and secrets, writes the HIGH and CRITICAL findings to the job summary, uploads SARIF
(category `trivy-image-<name>`; skipped for pull requests from forks, whose token is read-only) and fails on
`fail-severity`: CRITICAL for the images, so HIGH findings are reported without blocking (the action's default is
HIGH and CRITICAL). It leaves out vulnerabilities without a fixed version (`ignore-unfixed: "true"`), which no change
here can fix: on 2026-12-02 both images had no fixable vulnerability and no secret, and the 36 unfixed findings were
all MEDIUM, in the Ubuntu 26.04 packages of the base image. The dev container is not scanned as an image (its base
image had 198 HIGH and CRITICAL OS vulnerabilities in December 2026, none of them fixable); its Dockerfile is covered
by the filesystem misconfiguration scan. The image SBOMs come from Syft, installed the same way as Trivy: a release
binary pinned by version and SHA-256 ([`install-syft`](../../.github/actions/install-syft/action.yml),
[Syft pin](container-images.md#syft-pin)).

### OpenSSF Scorecard

[`ossf/scorecard-action`](https://github.com/ossf/scorecard-action) runs on pushes to `master`,
`branch_protection_rule` events and manual dispatch (no schedule). It uploads SARIF to the Security tab and publishes the results
to api.scorecard.dev (`publish_results: true`), which serves the README badge. Publishing requires `id-token: write`
on the Scorecard job and restricts the workflow: no workflow-level `env` or `defaults`, no workflow-level write
permissions, and only approved actions (no `run` steps) in the Scorecard job. `cache-mode: none` blocks the Actions
cache for the whole workflow. actionlint 1.7.12 does not know the `cache-mode` key yet; run it as
`actionlint -ignore 'unexpected key "cache-mode"'`.

### Proven only on GitHub

Local runs cover the scans themselves and the lint (actionlint with shellcheck, the workflow and Dependabot JSON
schemas). These parts can only be proven on GitHub:

- the SARIF uploads to code scanning (CodeQL, Trivy, Scorecard) and the alerts in the Security tab;
- the CodeQL C# extraction with the .NET 11 SDK and the Aspire CLI;
- the Scorecard publication (OIDC-signed) and the badge, after the first run on `master`;
- dependency review, which needs a pull request and the dependency graph;
- the Dependabot labels, groups and cooldown, on the next weekly run;
- the `web-coverage-comment` pull request comment (posted, then updated in place) on the first pull request;
- the `diagrams` job's browser gate with the runner's Google Chrome (verified locally on macOS; the byte-identical
  render was also verified on Linux, in a `node:lts` container on linux/amd64);
- the GHCR push of the images, their build provenance and SBOM attestations, and `gh attestation verify` against the
  pushed digests, on the first push to `master` ([container images](container-images.md#verified-only-on-master));
- the deploy workflow: on GitHub only that it is skipped (green) without the Azure variables; everything else needs a
  subscription and is out of scope ([Deploy workflow](#what-is-verified-locally-and-what-is-out-of-scope)).

## Planned

| Capability | Issue |
|---|---|
| Promoting the attested GHCR images to Azure Container Registry by digest instead of building them in the deploy job ([container images](container-images.md#azure-container-registry-59)) | #59 follow-up |
| On-demand gates (k6, mutation testing); the full E2E suite and the ZAP scan exist (`e2e-full.yml`, `zap.yml`) and run by hand, never on a schedule | [Test strategy §4.1](../testing/test-strategy.md#41-gates) |

The gates each stage must pass are defined in the [test strategy §4](../testing/test-strategy.md#4-quality-gates-per-pipeline-stage).
