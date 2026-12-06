# Contributing to CareBridge

Thanks for contributing. CareBridge is a portfolio-grade reference implementation of a healthcare care-coordination platform, and contributions should keep that scope clear, technically defensible, and safe to share publicly.

Even as a mostly solo project, every change follows the same visible workflow: **issue → branch → small PR → CI → squash merge**. This document describes that workflow and the Definition of Done every change has to meet.

## Before You Start

- Read [README.md](README.md) for project context and architecture.
- Read [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md) before participating.
- Read [SECURITY.md](SECURITY.md) before reporting vulnerabilities or handling sensitive material.
- Read the [test strategy](docs/testing/test-strategy.md) and the [architecture decision records](docs/decisions/README.md) for the area you are changing.
- Read the [solution structure guide](docs/developer/solution-structure.md) before adding or changing v2 code. It covers the layout, the dependency rules between contexts, vertical slices, the `carebridge-context` template and the architecture tests.
- Search existing issues and pull requests before starting duplicate work.

## Scope and Guardrails

- This repository uses synthetic data only ([ADR-010](docs/decisions/010-synthetic-data-only.md)). Do not add real patient data, PHI, production credentials, or confidential customer information.
- Keep changes aligned with the stated project goals: cloud-native healthcare workflow design, operational maturity, and clear architectural boundaries.
- Avoid changing unrelated files in the same pull request.
- If you change APIs, contracts, infrastructure behavior, or architecture assumptions, update the relevant docs in `docs/`.

## Development Setup

Prerequisites: .NET 11 SDK, Docker Desktop, Node.js LTS (24 or 26) with pnpm (`npm install --global corepack && corepack enable pnpm`), the Aspire CLI (`curl -sSL https://aspire.dev/install.sh | bash`), gitleaks and lefthook. The [dev container](.devcontainer/devcontainer.json) (local or GitHub Codespaces) has all of them installed.

Run the whole stack (containers, migrations, the v2 contexts, the BFF and the v2 SPA) with one command from the repository root:

```bash
aspire run
```

Build and test:

```bash
dotnet build CareBridge.slnx
dotnet test CareBridge.slnx   # includes the AppHost smoke test, which needs Docker
dotnet format --verify-no-changes CareBridge.slnx   # full format and code-style check
```

Frontend, the v2 SPA in `src/Frontend` ([README](src/Frontend/README.md)):

```bash
cd src/Frontend
pnpm install          # after changing package.json, commit pnpm-lock.yaml with it
pnpm dev              # Vite dev server
pnpm lint             # ESLint, zero warnings
pnpm typecheck        # TypeScript 7
pnpm format:check     # Prettier; `pnpm format` fixes
pnpm test             # Vitest, every test once; `pnpm test:watch` re-runs on change
pnpm test:coverage    # the tests with coverage and the coverage gates, as in CI
pnpm build            # type-check + production build
```

For additional setup details, see [docs/developer/local-development.md](docs/developer/local-development.md).

## Adding or updating a NuGet package

Package versions are pinned centrally in [`Directory.Packages.props`](Directory.Packages.props), and every project commits a NuGet lock file, `packages.lock.json`, next to its `.csproj` (#172). The lock file records the whole package graph, transitive packages included, with the content hash of every package. CI restores in **locked mode**: it installs exactly what the lock files say, checks each package against its hash, and fails instead of resolving a different graph.

To add, update or remove a package:

1. Change the `<PackageVersion>` in `Directory.Packages.props`, and the `<PackageReference>` (without a version) in the `.csproj` if a project gains or loses the package.
2. Restore the solution. Locally the restore is not locked, so it rewrites the lock files that changed:

   ```bash
   dotnet restore CareBridge.slnx
   ```

   A restore normally keeps a lock file that still matches its project, even when a newer transitive version exists. To re-resolve a project's whole graph, for example to pick up a fixed transitive version, add `--force-evaluate`.
3. Commit the changed `packages.lock.json` files with the props and project changes. `git status` shows which ones changed; usually several, because a package reaches every project that references it directly or through a project reference.

The same applies to a new project: its first restore writes its lock file, which is committed with it. A new context from the `carebridge-context` template is a new set of projects: after `dotnet new`, run `dotnet restore CareBridge.slnx` and commit the new lock files together with the updated lock files of `tests/Architecture.Tests` and `tests/Contracts.Tests`, which reference every context ([template README](templates/carebridge-context/README.md#use-it)).

**"NU1004: The packages lock file is inconsistent with the project dependencies" in CI** means a lock file no longer matches its project: a package or project reference changed without a restore, or the lock file was not committed. Run `dotnet restore CareBridge.slnx` and commit the lock files. To reproduce CI's check locally, run `CI=true dotnet restore CareBridge.slnx` (or `dotnet restore CareBridge.slnx --locked-mode`). A **NU1403** (package content hash validation failed) means a downloaded package differs from the one recorded in the lock file. Do not regenerate the lock file to make it pass: find out where the different package came from (a package source or a cache), as it can be a tampered package.

Two details to know:

- The projects that EF Core migration bundles are built from (`src/Contexts`, `src/BuildingBlocks`, `src/ServiceDefaults` and `tests/Data.Sample/Data.Sample.Persistence`) declare the bundle runtimes (`CareBridgeBundleRuntimeIdentifiers` in [`Directory.Build.props`](Directory.Build.props)), so their lock files also hold one section per runtime. `scripts/build-migration-bundles.sh` builds only for those runtimes.
- The lock files do not depend on the operating system or the processor (checked on macOS arm64, Linux arm64 and Linux x64): a restore on any machine must leave them unchanged. Never make a package reference conditional on the platform.

Dependabot's NuGet updates change `Directory.Packages.props` and the lock files in the same pull request.

## Secret hygiene

- After cloning, install [gitleaks](https://github.com/gitleaks/gitleaks#installing) and [lefthook](https://lefthook.dev), then run `lefthook install` once (see [Git hooks](#git-hooks)). The `pre-commit` hook runs `gitleaks git --pre-commit --staged --redact` and blocks commits that contain secrets. The `gitleaks` [CI check](#continuous-integration) runs the same rules on every pull request's commits, and Trivy's secret scanner runs on the whole tree.
- Never commit real values: no passwords, keys, tokens, or connection strings with real credentials, not even local-only development ones. Tracked files (`appsettings*.json`, docs, tests) use placeholders such as `<generate-a-strong-local-password>` or `Password=PLACEHOLDER`.
- Local credentials are Aspire parameters: the AppHost generates them on first run and stores them outside the repository (`aspire secret list`), then injects them into the services as environment variables over the `Password=PLACEHOLDER` values in `appsettings.Development.json`.
- Do not bypass the hook with `--no-verify`. If gitleaks reports a false positive or a genuinely public value, add a narrowly scoped entry to `.gitleaks.toml` or `.gitleaksignore` with a comment explaining why, and record it in the latest report under `docs/security/`.
- If a real secret is committed, treat it as compromised: rotate it first, then follow [SECURITY.md](SECURITY.md).

## Git hooks

[lefthook](https://lefthook.dev) runs the checks in [`lefthook.yml`](lefthook.yml) on every commit. Install it once per clone with `lefthook install`; the dev container does this in its `postCreateCommand`.

| Hook | Job | What it checks |
|---|---|---|
| `pre-commit` | `gitleaks` | Staged changes contain no secrets (see [Secret hygiene](#secret-hygiene)). |
| `pre-commit` | `dotnet-format` | Staged `*.cs` files match `.editorconfig` whitespace and formatting rules (`dotnet format whitespace --folder`, about two seconds, no restore). |
| `pre-commit` | `lint-web` | Staged files under `src/Frontend` pass Prettier and ESLint (zero warnings). Skipped with a message when `node_modules` is missing. |
| `pre-commit` | `test-web` | The Vitest unit tests related to the staged TypeScript files under `src/Frontend` pass (`vitest related --run --project unit`, a few seconds, no coverage). Skipped with a message when `node_modules` is missing. |
| `commit-msg` | `conventional-commits` | The message follows [Conventional Commits](#3-conventional-commits), checked by [`scripts/check-commit-msg.sh`](scripts/check-commit-msg.sh). Merge, `git revert` and `fixup!`/`squash!`/`amend!` commits pass unchecked. |

The hooks only check; they never rewrite your files. The pre-commit format check is deliberately limited to whitespace so that it stays fast. The full check also covers code style and import order, and the required `format` [CI check](#continuous-integration) runs it on every pull request; run it before opening one:

```bash
dotnet format --verify-no-changes CareBridge.slnx   # report
dotnet format CareBridge.slnx                       # fix
```

Do not bypass the hooks with `--no-verify`.

## Development workflow

### 1. Issue first

Every change starts from a GitHub issue, including documentation and chores. Use the issue forms under **New issue** (bug report, feature request, task, documentation). The issue states the context, the scope, the acceptance criteria and the **test requirements** that the pull request has to satisfy. Discuss large or cross-cutting changes in the issue before writing code.

### 2. Branch names

Create one short-lived branch per issue from `master`, named `<type>/<issue>-<slug>`:

| Prefix | Use for | Example |
|---|---|---|
| `feature/` | New capability or behavior | `feature/63-create-case-endpoint` |
| `bugfix/` | Defect fixes | `bugfix/118-cursor-off-by-one` |
| `docs/` | Documentation and ADRs only | `docs/32-contributing-workflow` |
| `chore/` | Tooling, CI, dependencies, repository hygiene | `chore/47-lefthook-commitlint` |

The slug is lowercase kebab-case and a few words long. External contributors fork the repository and use the same naming in their fork.

### 3. Conventional Commits

Commit messages and pull request titles follow [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/):

```text
<type>(<optional scope>): <imperative summary in lowercase>
```

| Type | Use for |
|---|---|
| `feat` | A new capability visible to users or API clients |
| `fix` | A bug fix |
| `security` | A fix or hardening that closes a security weakness (listed under **Security** in the changelog) |
| `docs` | Documentation and ADRs only |
| `style` | Formatting only (whitespace, import order), no code change |
| `test` | Adding or fixing tests without changing production behavior |
| `refactor` | A code change that neither fixes a bug nor adds a feature |
| `perf` | A performance improvement |
| `build` | Build system, project files, package versions |
| `ci` | GitHub Actions workflows and CI configuration |
| `chore` | Other maintenance that does not touch `src/` or tests |
| `revert` | Reverting an earlier commit |

The scope is optional. Use a bounded context (`care-management`, `monitoring`, `coordination`, `notifications`, `audit`, `insights`, `bff`) or an area (`adr`, `testing`, `security`, `contributing`). Examples:

```text
feat(care-management): add discharge milestone to care plans
fix(bff): forward correlation id on retried requests
docs(adr): add ADR-019 test strategy and quality gates
```

Mark breaking changes with `!` after the type or scope (`feat(monitoring)!: …`) and a `BREAKING CHANGE:` footer that explains the migration.

The subjects on `master` become the [changelog and the release notes](docs/developer/releasing.md#how-the-changelog-is-built): `feat` is listed under Added, `fix` under Fixed, `security` under Security, and `style` and `chore` are left out. Write subjects for a reader of the changelog.

### 4. Small pull requests

- Aim for **100–400 changed lines** per pull request, excluding generated files, lockfiles and snapshots. Smaller is better when the change still makes sense on its own.
- Split larger work into a sequence of pull requests (for example: domain model, then endpoint, then UI) or into sub-issues. Each pull request must build, pass CI and leave `master` releasable.
- Keep refactoring and behavior changes in separate pull requests.

### 5. Opening the pull request

- Fill in the [pull request template](.github/pull_request_template.md): summary, why, the test types you ran, screenshots for UI changes, and the checklist.
- Put `Closes #<issue>` in the body so the issue closes when the pull request merges.
- Use a Conventional Commit title of at most **92 characters**, because it becomes the commit on `master` (see below) and GitHub appends ` (#<number>)` to it. The `pr-title` check enforces both and runs again when you edit the title.
- Call out breaking changes, schema changes, or infrastructure changes explicitly.

### 6. Merging

- The `master` ruleset requires a pull request: nobody pushes to `master` directly, force pushes and branch deletion are blocked, and all review threads must be resolved.
- **Squash merge only.** The pull request becomes a single commit on `master`, and its title becomes the commit subject. For a single-commit pull request GitHub suggests the commit's own message instead, so keep the commit subject and the pull request title identical.
- History on `master` is **linear**: no merge commits. Update your branch by rebasing on `master` when needed.
- The head branch is deleted automatically after the merge.
- Every required [CI check](#continuous-integration) must be green before the merge.

### 7. Releases

Releases are GitHub releases (the pre-releases `v2.0.0-alpha.1` to `v2.0.0-alpha.7` for milestones M1 to M7, then `v2.0.0`) whose notes come from the Conventional Commit subjects on `master`, plus the release's known limitations. The maintainer cuts releases with `scripts/release.sh` (release-please); see [docs/developer/releasing.md](docs/developer/releasing.md). Contributors do nothing beyond good pull request titles; [`CHANGELOG.md`](CHANGELOG.md) is generated, so do not edit it by hand.

## Continuous integration

[`.github/workflows/ci.yml`](.github/workflows/ci.yml) runs on every pull request, on every push to `master` and on manual dispatch. A new push to a pull request cancels the run it supersedes. The jobs run in parallel and the workflow targets **under 12 minutes**. The workflow token is read-only (`permissions: contents: read`), except in `web-coverage-comment`, which may only write pull request comments; every action is pinned to a full commit SHA, and [Dependabot](.github/dependabot.yml) keeps the pins, the NuGet and npm packages and the dev container current.

| Check (job) | What it proves | Reproduce locally |
|---|---|---|
| `build` | The solution restores in locked mode (the committed `packages.lock.json` files, see [Adding or updating a NuGet package](#adding-or-updating-a-nuget-package)) and builds in Release with zero warnings (`-warnaserror`). Uploads `artifacts/openapi/*.json` once contexts exist. | `CI=true dotnet restore CareBridge.slnx && dotnet build CareBridge.slnx -c Release -warnaserror` |
| `format` | The code follows `.editorconfig`. On failure it uploads a `format-report` artifact. | `dotnet format CareBridge.slnx --verify-no-changes` (drop `--verify-no-changes` to fix) |
| `migration-bundles` | The EF Core migration bundles build: one per context with migrations, plus the data building block's sample. | `BUNDLE_RUNTIME=linux-x64 scripts/build-migration-bundles.sh` and `scripts/build-migration-bundles.sh tests/Data.Sample/Data.Sample.Persistence` |
| `unit-tests` | Acceptance-case catalogs, building-block tests and context domain and API tests: everything with `Category!=Integration`. | `scripts/ci/run-tests.sh unit` |
| `architecture-tests` | The ArchUnitNET rules and their self-tests, plus the [architecture skip policy](docs/testing/test-strategy.md#44-the-pr-gate-today-and-skipped-tests). | `scripts/ci/run-tests.sh architecture && scripts/ci/check-architecture-skips.sh` |
| `contract-tests` | Event schema snapshots, schema compatibility and the PHI guard. | `scripts/ci/run-tests.sh contract` |
| `context-template` | The `carebridge-context` template generates a context that builds with zero warnings, is formatted, and passes its own tests, the architecture tests (no skips) and the contract tests. It works in a throwaway copy, never in `src/Contexts`. Needs Docker. | `scripts/ci/verify-context-template.sh` |
| `azure-infra` | `infra/azure` is exactly the Bicep that `aspire publish --environment dev` generates from the AppHost, it passes `bicep build` and `bicep lint`, and Trivy's Azure checks find nothing beyond `.trivyignore.yaml`. No Azure account needed (the templates are a reference; this project does not deploy them). After an AppHost change that alters the Azure model, regenerate with `scripts/ci/verify-azure-infra.sh --update` and commit `infra/azure`. The deploy and teardown scripts in `scripts/azure` pass ShellCheck and their tests against a fake Azure CLI; `infra/entra/setup-entra.ps1` passes PSScriptAnalyzer, `-PlanOnly` checks and its test against a fake Microsoft Graph. | `scripts/ci/verify-azure-infra.sh` (the security scan runs when Trivy at the version pinned in `.github/actions/install-trivy` is installed), then `shellcheck scripts/azure/*.sh scripts/azure/tests/*`, `scripts/azure/tests/cd-scripts.test.sh` and `pwsh -NoProfile -File scripts/ci/verify-entra-setup.ps1` (or in Docker, see `infra/entra/README.md`) |
| `kubernetes-chart` (not required yet) | `deploy/kubernetes/chart` is exactly the Helm chart that `aspire publish` generates with `AppHost__PublishTarget=Kubernetes`, it passes `helm lint --strict`, and the rendered chart and the kind manifests are valid Kubernetes objects (kubeconform). No cluster needed. After an AppHost change that alters the Kubernetes model (a new resource, parameter, reference or environment variable usually does), regenerate with `scripts/ci/verify-kubernetes-manifests.sh --update` and commit `deploy/kubernetes/chart` ([Kubernetes](docs/deployment/kubernetes.md)). | `scripts/ci/verify-kubernetes-manifests.sh`, then `shellcheck scripts/ci/kubernetes-tools.sh scripts/ci/kind-deploy.sh scripts/ci/verify-kubernetes-manifests.sh` |
| `integration-tests` | `Category=Integration` tests and `*.Integration.Tests` projects against real containers, with `CAREBRIDGE_REQUIRE_DOCKER=true`. Needs Docker and the Aspire CLI. | `CAREBRIDGE_REQUIRE_DOCKER=true scripts/ci/run-tests.sh integration` |
| `resilience-tests` (not required yet) | The resilience scenarios of `tests/Resilience.Tests` (#92): the CareManagement API survives a broker outage and a PostgreSQL restart without losing an event, and a poison message is dead-lettered, then replayed with the [dead-letter tool](tools/DeadLetters/README.md). Needs Docker. | `CAREBRIDGE_REQUIRE_DOCKER=true scripts/ci/run-tests.sh resilience` |
| `apphost-smoke` | The whole AppHost starts and every resource becomes healthy (`tests/CareBridge.AppHost.Tests`). Needs Docker and the Aspire CLI. | `CAREBRIDGE_REQUIRE_DOCKER=true scripts/ci/run-tests.sh apphost` |
| `e2e-smoke` | The Playwright `@smoke` tests of [`tests/e2e`](tests/e2e/README.md) pass against the AppHost, which their global setup starts and stops: each persona signs in through the real Keycloak login page, sees exactly its navigation, gets the 403 page for a screen its role lacks and signs out, a deep link survives the sign-in, and a case taken in through the intake form opens with its care plan activated (the first core journey, #90); every page passes an axe scan. Also lints, type-checks and format-checks `tests/e2e`. Always uploads the `e2e-smoke` artifact (HTML report, traces, videos, screenshots, AppHost logs). Needs Docker, the Aspire CLI, pnpm and a trusted development certificate. | `dotnet build CareBridge.slnx && cd tests/e2e && pnpm install --frozen-lockfile && pnpm exec playwright install chromium && pnpm lint && pnpm typecheck && pnpm format:check && pnpm test:smoke` |
| `web` | The v2 SPA installs from its lockfile under pnpm's supply-chain settings, passes ESLint with zero warnings, type-checks with TypeScript 7, is formatted (Prettier), passes its Vitest tests with the coverage gates (70 % of the lines in `src/features`, 60 % in all of `src`), passes every Storybook story as an interaction and axe test in Chromium in both themes, and builds. Writes the coverage summary to the job summary and uploads `web-coverage`. | `cd src/Frontend && pnpm install --frozen-lockfile && pnpm lint && pnpm typecheck && pnpm format:check && pnpm test:coverage && pnpm exec playwright install chromium && pnpm test:storybook && pnpm build` |
| `web-visual` | The screenshots of the stories tagged `visual`, light and dark, match the committed baselines, in the Playwright container on an arm64 runner. Uploads `storybook-static`; on failure the report and new baselines. | `cd src/Frontend && pnpm build-storybook && pnpm test:visual` (Docker; arm64, see `src/Frontend/README.md`) |
| `release-config` | The release-please configuration matches its schemas and a release-please dry run succeeds; the job summary previews the next version and changelog entry ([releasing](docs/developer/releasing.md#ci-checks)). | `scripts/release.sh release-pr --dry-run --preview-ref HEAD` (needs `gh auth login`) |
| `coverage` | Merges the coverage of all test jobs into one report and fails when a `*.Domain` project is below 80 % line coverage. | `scripts/test-coverage.sh`, then `python3 scripts/ci/domain-coverage-gate.py artifacts/coverage/report/Cobertura.xml` |
| `web-coverage-comment` (not required) | Posts the `web` coverage summary as a pull request comment and updates it on later pushes. Skipped for pull requests from forks and Dependabot, whose token is read-only. | `cd src/Frontend && pnpm test:coverage && node scripts/coverage-summary.ts` |

[`.github/workflows/pr-title.yml`](.github/workflows/pr-title.yml) runs the `pr-title` check: the pull request title is a Conventional Commit of at most 92 characters (`scripts/check-commit-msg.sh --pr-title`). It is a separate workflow because it also runs when the title is edited. Reproduce it with `printf '%s\n' "<title>" > /tmp/title && scripts/check-commit-msg.sh --pr-title /tmp/title`.

[`.github/workflows/images.yml`](.github/workflows/images.yml) builds the container images on every pull request and on `master` ([container images](docs/deployment/container-images.md)). Its `images` check is the one to require: it passes only when every `image (<name>)` job passed, whatever the number of images.

| Check (job) | What it proves | Reproduce locally |
|---|---|---|
| `images` | Every project with `<CareBridgeImageName>` (today `bff` and `bff-migrator`) builds as a chiseled linux/amd64 image with SDK container publishing, under 120 MB compressed, running as UID 1654, with the source and revision labels; it starts on a read-only root filesystem (the BFF answers `/health/live` and serves the SPA with its CSP, a migrator migrates an empty PostgreSQL database); Trivy finds no fixable CRITICAL vulnerability and no secret (HIGH is reported); Syft writes its SPDX SBOM (`sbom-<name>` artifact). On `master` only, the `publish (<name>)` jobs push to `ghcr.io/artemsemdev/carebridge-<name>` and attest the provenance and the SBOM. | `cd src/Frontend && pnpm install --frozen-lockfile && pnpm build && cd -`, then for each image `scripts/ci/container-images.sh build <name> && scripts/ci/container-images.sh smoke <name>` (Docker; `CAREBRIDGE_IMAGE_RID=linux-arm64` on Apple silicon), `trivy image --scanners vuln,secret --ignore-unfixed --severity CRITICAL --exit-code 1 carebridge-<name>:sha-<commit>` and `scripts/ci/container-images.sh sbom <name>` (needs `syft`) |

The whole E2E suite runs on demand in [`.github/workflows/e2e-full.yml`](.github/workflows/e2e-full.yml) (`e2e-full`, Actions → Run workflow; there are no scheduled runs); reproduce it with `pnpm test` in `tests/e2e`. A red full run is triaged as [test strategy §7](docs/testing/test-strategy.md#7-test-failure-triage) describes.

[`.github/workflows/kubernetes.yml`](.github/workflows/kubernetes.yml) (`kind-smoke`) installs that chart on a kind cluster and runs the `@smoke` tests against it, on pull requests that change `deploy/kubernetes/**`, `src/AppHost/**`, `infra/keycloak/**` or its scripts, and on manual dispatch. Reproduce it with `scripts/ci/kind-deploy.sh` ([running it on kind](docs/deployment/kubernetes.md#running-it-on-kind)); it needs Docker and the ports 7100 and 7180, so stop a running AppHost first.

A further workflow, [`.github/workflows/devcontainer.yml`](.github/workflows/devcontainer.yml), builds the dev container on linux/amd64 and runs the build and the tests without Docker inside it. It runs on pull requests that change `.devcontainer/**`, `global.json` or `Directory.Packages.props`, weekly and on demand, and is not a required check.

Security workflows run next to CI ([CI/CD Pipeline, "Security workflows"](docs/deployment/ci-cd.md#security-workflows)). Their findings appear in the job summaries and, for the scanners, in the repository's **Security** tab:

| Check (job) | Workflow | What it proves | Reproduce locally |
|---|---|---|---|
| `codeql (csharp)`, `codeql (javascript-typescript)`, `codeql (actions)` | [`codeql.yml`](.github/workflows/codeql.yml) | CodeQL (`security-extended`) finds no new alerts in C#, the SPA or the workflows. GitHub's `CodeQL` check run reports new alerts on the pull request. | [CodeQL CLI](https://docs.github.com/code-security/codeql-cli) (optional) |
| `dependency-review` | [`dependency-review.yml`](.github/workflows/dependency-review.yml) | The pull request adds no dependency with a high or critical vulnerability and none under GPL, AGPL or SSPL. Does not see NuGet versions (central package management); Trivy covers those. | `cd src/Frontend && pnpm audit --audit-level high` (npm packages only) |
| `gitleaks` | [`gitleaks.yml`](.github/workflows/gitleaks.yml) | The pull request's commits contain no secrets (full history on `master`). Same rules as the pre-commit hook. | `gitleaks git --redact --log-opts="origin/master..HEAD" .` |
| `trivy-fs` | [`trivy.yml`](.github/workflows/trivy.yml) | No fixable HIGH or CRITICAL vulnerability in the pinned NuGet and npm packages (unfixed ones are reported, not gated), no secret, no misconfiguration, except the reviewed entries in `.trivyignore.yaml`. | `trivy fs .` from the repository root (reads `trivy.yaml`) |
| `scorecard` (push to `master` and weekly only) | [`scorecard.yml`](.github/workflows/scorecard.yml) | OpenSSF Scorecard rating, published to the README badge. Not a gate. | — |

A security finding is fixed, not suppressed. If it is a false positive or a deliberate, documented choice, accept it narrowly with its reason: secrets in `.gitleaks.toml` or `.gitleaksignore` (see [Secret hygiene](#secret-hygiene)), Trivy findings in `.trivyignore.yaml` with the path and a statement (and an `expired_at` date for vulnerabilities), CodeQL alerts by dismissing them in the Security tab with a reason.

All `ci.yml` checks except `web-coverage-comment`, plus `pr-title` and `images` (`images.yml`), are **required** by the `master` ruleset: a pull request cannot merge until they pass. Renaming a job renames its check, so a rename updates the ruleset in the same pull request.

Where to read the results:

- Each test job writes a **job summary** (the run's **Summary** page, linked from the pull request's checks): passed, failed and skipped counts per test project, the failure messages and the skipped tests with their reasons. `scripts/ci/trx-summary.py` builds it from the TRX files.
- Each test job uploads its TRX files and raw coverage as a `test-results-<suite>` artifact.
- The `coverage` job adds the merged coverage summary to its job summary and uploads the HTML report as the `coverage-report` artifact.

**The README coverage badges** are static [shields.io](https://shields.io) badges, like the mutation badge below: "line coverage (domain)" is the lowest line coverage of the `*.Domain` projects in the `coverage-report` artifact (`Summary.txt`), rounded, and "line coverage (SPA)" is the line coverage of all of `src` in the `web` job's coverage summary. Nothing updates them automatically; after a run on `master`, change them in `README.md` when a rounded number changed.

`scripts/ci/run-tests.sh` writes the same TRX files and coverage locally to `artifacts/test-results/<suite>/`; summarize them with `python3 scripts/ci/trx-summary.py artifacts/test-results/<suite>`. The script builds in Release unless `CONFIGURATION` is set. Test projects are selected by name (`tests/**/*Tests.csproj`), so a new context's `<Context>.Domain.Tests`, `.Api.Tests` and `.Integration.Tests` projects run in the right jobs without workflow changes.

### Mutation testing

[`.github/workflows/mutation.yml`](.github/workflows/mutation.yml) runs mutation testing (#95, [test strategy §4.5](docs/testing/test-strategy.md#45-mutation-testing)): Stryker.NET on every `*.Domain` project and StrykerJS on the SPA's `src/features`. It runs on demand (Actions → "Mutation testing" → Run workflow), before each release, and on pull requests that change the mutation set-up (the Stryker configurations, `scripts/ci/run-mutation.sh`, `scripts/ci/mutation-summary.py`, `tests/Directory.Build.targets`, the workflow); there is no schedule. It is not a required check.

| Check (job) | What it proves | Reproduce locally |
|---|---|---|
| `domain (<Context>)` | The context's domain tests kill at least 60 % of the mutants of `<Context>.Domain` (Stryker.NET's break threshold, ADR-019). Uploads the HTML and JSON report as `mutation-<Context>.Domain`. | `dotnet tool restore && scripts/ci/run-mutation.sh <Context>` (every context without an argument; `MUTATION_CONCURRENCY=4` on a busy machine) |
| `web (<feature>)` | The StrykerJS score of `src/features/<feature>`, a reported trend with no threshold. Uploads `mutation-Frontend.features.<feature>`. | `cd src/Frontend && MUTATION_FEATURE=<feature> pnpm test:mutation` (all of `src/features` without the variable) |
| `summary` | Writes every score to the run's summary and fails when a `*.Domain` project is below 60 % or has no report. | `python3 scripts/ci/mutation-summary.py artifacts/mutation` |

The reports are in `artifacts/mutation/<project>/reports/` (gitignored); open `mutation-report.html`. Run the workflow before a release and after changing domain rules or their tests.

**The README badge** is a static [shields.io](https://shields.io) badge with the score of all `*.Domain` projects together. Nothing updates it automatically, so the workflow needs no secret, no token with write access and no external dashboard: after a run on `master`, copy the badge line from the `summary` job's summary into `README.md` when the rounded score changed.

## Diagrams and PR walkthrough diagrams

The diagrams in [`docs/diagrams`](docs/diagrams/README.md) are [Archify](https://github.com/tt-a1i/archify) diagrams-as-code: a JSON source, its rendered HTML and PNG/WebP exports in `docs/images`. [docs/diagrams/README.md](docs/diagrams/README.md) explains how to install the pinned toolchain (`scripts/ci/install-archify.sh`) and has the step-by-step checklist for adding or changing a diagram. [`.github/workflows/diagrams.yml`](.github/workflows/diagrams.yml) runs on every pull request that touches the diagrams, their exports or the toolchain and fails when a render is stale or a linked export is missing; reproduce it with `scripts/ci/verify-diagrams.sh` and `scripts/ci/verify-diagrams.test.sh`. It is not a required check.

**PR walkthrough diagrams.** The pinned toolchain also installs the `archify-pr` skill, which turns a pull request into change-marked before/after diagrams and an optional animated walkthrough. Use it for a *material* pull request, one that:

- changes the topology or responsibilities across two or more layers or three or more modules (for example a new integration event between contexts, a new BFF route to a context API);
- changes messaging behavior: the outbox, a subscription, retries, idempotency, dead-lettering, or a state machine's transitions;
- changes a database schema or migration, a public API contract (OpenAPI) or an integration event contract.

Do not use it for documentation, dependency updates, formatting, tests alone, or a small edit of one or two files.

How: from Claude Code with the skills installed, ask the agent to visualize the pull request with `archify-pr`; it follows `.claude/skills/archify-pr/references/pr-workflow.md`. By hand, run the same steps with `node .claude/skills/archify-pr/bin/archify-pr.mjs`: `pr preflight --repo-root . --base origin/master --json` (prints the policy below and whether the diff looks material), write the `pr-pack.json` manifest that the workflow reference describes, then `pr validate <pr-pack.json> --repo-root . --json`, `pr build <pr-pack.json> --out-dir .archify/pr-<number> --repo-root . --json`, `pr attach <number> --manifest .archify/pr-<number>/pr-pack.receipt.json --target comment --dry-run --json`, and the same `pr attach` without `--dry-run`. `pr attach` uploads the images with your own `gh` login and keeps one comment that later runs update.

Attach to a **comment**, not the description: squash merges use the pull request description as the commit message on `master`, which must not carry a diagram pack. Nothing posts diagrams automatically: no workflow runs `archify-pr`, and a repository rule cannot switch it to proactive mode (Archify treats such a rule as `ask`). The policy line that `pr preflight` reads from this file:

[archify pr: ask, target=comment]

## Definition of Done

A change is done when all of the following are true. Tick what applies in the pull request, and say why for any item that does not apply.

- [ ] **Acceptance criteria** in the issue are met and ticked, including its test requirements.
- [ ] **Tests per the strategy**: the test types the change needs are implemented and green in CI, as defined in the [test strategy](docs/testing/test-strategy.md) and its [Definition of Done test checklist (§10)](docs/testing/test-strategy.md#10-definition-of-done-test-checklist).
- [ ] **Docs and ADRs updated**: READMEs, runbooks and developer docs reflect the change, and any architecturally significant decision is recorded as a new or superseding ADR (see [docs/decisions/README.md](docs/decisions/README.md)).
- [ ] **OpenAPI and contract snapshots updated**: API and integration-event changes update the OpenAPI and JSON Schema snapshots, and breaking changes carry a version bump.
- [ ] **Telemetry**: new flows emit traces, metrics and structured logs, with trace context propagated across HTTP and messaging.
- [ ] **Accessibility**: UI changes are checked for WCAG 2.2 AA (automated axe checks plus keyboard and screen-reader spot checks).
- [ ] **Zero build warnings**: warnings are treated as errors, and lint, format and type checks pass.
- [ ] **No secrets**: no credentials, tokens or connection strings with real values in code, config, fixtures, logs or screenshots (see [Secret hygiene](#secret-hygiene)).
- [ ] **Synthetic data only**: fixtures, seed data, snapshots, screenshots and traces contain no real PHI ([ADR-010](docs/decisions/010-synthetic-data-only.md)).

## Coding Expectations

- Preserve clear service boundaries. Shared code belongs in a building block (`src/BuildingBlocks/`) only when the dependency is truly cross-cutting; contexts share nothing but their `*.Contracts`.
- Keep public contracts explicit and versionable. If an API or event contract changes, document it.
- Match the existing style of the area you touch instead of reformatting unrelated code.
- Do not introduce placeholder integrations, fake compliance claims, or misleading production-readiness statements.

## Review Process

- Maintainers may request changes before merging.
- Cross-cutting work may require updates to docs, tests, or ADRs before approval.
- Stale or out-of-scope pull requests may be closed to keep the repo maintainable.

## Reporting Security Issues

Do not open public issues for vulnerabilities. Follow [SECURITY.md](SECURITY.md) instead.
