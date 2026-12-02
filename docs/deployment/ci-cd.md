# CI/CD Pipeline

**Document type:** Pipeline reference
**Status:** Living document
**Last updated:** 2026-12-02

---

CareBridge uses **GitHub Actions**. All workflow definitions live in [`.github/workflows/`](../../.github/workflows/).
This page describes what exists today and what the v2 rewrite adds. The earlier version of this page described a
planned AKS and Helm pipeline with `develop` and `main` branches that was never built (finding F15 in the
[rewrite plan](../v2/rewrite-plan.md)); v2 deploys to Azure Container Apps instead
([ADR-017](../decisions/017-azure-container-apps-hosting.md)).

## What runs today

| Workflow | Trigger | Purpose | Issue |
|---|---|---|---|
| [`ci.yml`](../../.github/workflows/ci.yml) | Every pull request, every push to `master`, manual dispatch | Build, format, migration bundles and all backend test suites; test and coverage summaries; release configuration check | [#44](https://github.com/artemsemdev/CareBridge/issues/44), [#46](https://github.com/artemsemdev/CareBridge/issues/46) |
| [`pr-title.yml`](../../.github/workflows/pr-title.yml) | Pull requests: opened, edited, synchronized, reopened | `pr-title`: the title is a Conventional Commit of at most 92 characters, because it becomes the squash commit subject and the changelog line ([releasing](../developer/releasing.md#ci-checks)) | [#46](https://github.com/artemsemdev/CareBridge/issues/46) |
| [`devcontainer.yml`](../../.github/workflows/devcontainer.yml) | Pull requests that change `.devcontainer/**`, `global.json` or `Directory.Packages.props`; weekly; manual dispatch | Builds the dev container on linux/amd64 (the Codespaces platform) and runs `dotnet build` and the tests without Docker (`Category!=Integration`, no AppHost smoke test) inside it. Not a required check. | [#47](https://github.com/artemsemdev/CareBridge/issues/47) |

[Dependabot](../../.github/dependabot.yml) opens weekly update pull requests for GitHub Actions, NuGet packages, the
legacy SPA's npm packages, and the dev container's features and base image. `Verify.XunitV3` is held below 33.0 for licensing reasons
([how to write tests §3](../testing/how-to-write-tests.md#3-snapshot-tests-verify)).

## CI workflow

```mermaid
graph LR
    T[pull request / push to master] --> B[build]
    T --> F[format]
    T --> M[migration-bundles]
    T --> U[unit-tests]
    T --> A[architecture-tests]
    T --> C[contract-tests]
    T --> I[integration-tests]
    T --> S[apphost-smoke]
    T --> W[legacy-web]
    T --> R[release-config]
    U --> V[coverage]
    A --> V
    C --> V
    I --> V
    S --> V
```

All jobs run in parallel on `ubuntu-latest`; only `coverage` waits for the test jobs. The workflow targets **under
12 minutes** ([test strategy](../testing/test-strategy.md) principle 2). Each job:

1. checks out the repository without persisting the token (`persist-credentials: false`);
2. runs the shared [`prepare-dotnet`](../../.github/actions/prepare-dotnet/action.yml) composite action: the .NET SDK
   from `global.json`, the NuGet package cache (keyed on `global.json`, `Directory.Packages.props`, the project files
   and the tool manifest; only `build` saves it) and, for jobs that build the solution, the Aspire CLI
   ([`scripts/ci/install-aspire-cli.sh`](../../scripts/ci/install-aspire-cli.sh)). Aspire 17 AppHosts resolve DCP and
   the dashboard from the CLI bundle at build time, so the CLI is installed before the build, at the version of
   `Aspire.Hosting.AppHost` in `Directory.Packages.props`;
3. runs its check, as described below.

| Job (required check) | Steps | Timeout |
|---|---|---|
| `build` | `dotnet restore`, `dotnet tool restore`, Release build with `-warnaserror`; uploads `artifacts/openapi/*.json` (the `openapi` artifact) once context APIs exist | 15 min |
| `format` | `dotnet format CareBridge.slnx --verify-no-changes`; on failure a `format-report` artifact and a hint in the job summary | 10 min |
| `migration-bundles` | `scripts/build-migration-bundles.sh` with `BUNDLE_RUNTIME=linux-x64` for every context with migrations (none until M3) and for `tests/Data.Sample/Data.Sample.Persistence`; uploads context bundles as `migration-bundles` | 15 min |
| `unit-tests` | `scripts/ci/run-tests.sh unit`: every test project except the dedicated suites, `Category!=Integration` | 15 min |
| `architecture-tests` | `scripts/ci/run-tests.sh architecture`, then `scripts/ci/check-architecture-skips.sh` ([skip policy](../testing/test-strategy.md#44-the-pr-gate-today-and-skipped-tests)) | 15 min |
| `contract-tests` | `scripts/ci/run-tests.sh contract` (`tests/Contracts.Tests`) | 15 min |
| `integration-tests` | `scripts/ci/run-tests.sh integration`: `Category=Integration` tests and `*.Integration.Tests` projects, with Docker and `CAREBRIDGE_REQUIRE_DOCKER=true` | 20 min |
| `apphost-smoke` | `scripts/ci/run-tests.sh apphost` (`tests/CareBridge.AppHost.Tests`), with Docker and `CAREBRIDGE_REQUIRE_DOCKER=true` | 25 min |
| `legacy-web` | `npm ci`, `npm run lint` and `npm run build` in `src/web/carebridge-ui` (the v0.6 SPA, until #51 replaces it) | 10 min |
| `release-config` | Validates `release-please-config.json` and `.release-please-manifest.json` against the schemas of the pinned release-please, then runs `scripts/release.sh release-pr --dry-run --preview-ref HEAD` and writes the next version and changelog entry to the job summary ([releasing](../developer/releasing.md#ci-checks)) | 10 min |
| `coverage` (not required) | Downloads the test results, merges coverage with ReportGenerator, writes the summary and uploads `coverage-report` | 10 min |

### Test results and coverage

- Every test job writes TRX files and Cobertura coverage (coverlet collector, [`coverage.runsettings`](../../coverage.runsettings))
  to `artifacts/test-results/<suite>/`, uploads them as `test-results-<suite>`, and writes a Markdown summary to the
  job summary with [`scripts/ci/trx-summary.py`](../../scripts/ci/trx-summary.py): counts per test project, failure
  messages and skipped tests with their reasons.
- The `coverage` job merges the coverage of all test jobs into `MarkdownSummaryGithub` (job summary), Cobertura and
  HTML (`coverage-report` artifact).
- None of this needs a token permission, so pull requests from forks get the same summaries.

### Security posture

- **Least privilege.** The workflow sets `permissions: contents: read` at the top level, and no job asks for more.
- **Pinned actions.** Every action is pinned to a full commit SHA with a `# vX.Y.Z` comment; Dependabot updates both.
- **No secrets.** CI uses no repository secrets. Test credentials are generated per run
  ([how to write tests §2](../testing/how-to-write-tests.md#2-the-test-harness-carebridgebuildingblockstesting)).
- **Superseded runs.** A new push to a pull request cancels the older run; runs on `master` always complete.
- CodeQL, dependency review, gitleaks, Trivy and OpenSSF Scorecard workflows are added by
  [#45](https://github.com/artemsemdev/CareBridge/issues/45).

### Required checks

The `master` ruleset ([#33](https://github.com/artemsemdev/CareBridge/issues/33)) requires `build`, `format`,
`migration-bundles`, `unit-tests`, `architecture-tests`, `contract-tests`, `integration-tests`, `apphost-smoke`,
`legacy-web`, `release-config` and `pr-title`.
The workflow has no path filters, so every pull request reports every required check. How to reproduce each check
locally: [CONTRIBUTING.md](../../CONTRIBUTING.md#continuous-integration).

## Releases

Releases are not cut by a workflow. The maintainer runs [`scripts/release.sh`](../../scripts/release.sh)
(release-please) with their own GitHub login, so that the release pull request, the tag and the GitHub release are
authored by the maintainer; CI only validates the configuration (`release-config`) and the pull request titles
(`pr-title`). See [Releasing](../developer/releasing.md).

## Planned

| Capability | Issue |
|---|---|
| Security and supply-chain workflows (CodeQL, dependency review, gitleaks, Trivy, OpenSSF Scorecard) | [#45](https://github.com/artemsemdev/CareBridge/issues/45) |
| Frontend lint, typecheck and tests; pre-commit hooks | [#47](https://github.com/artemsemdev/CareBridge/issues/47) and the frontend issues |
| Container images with SBOM and provenance attestations | [#58](https://github.com/artemsemdev/CareBridge/issues/58) |
| CD: GitHub OIDC to Azure, `aspire deploy` to Azure Container Apps, migration jobs, post-deploy smoke tests | [#59](https://github.com/artemsemdev/CareBridge/issues/59) |
| Nightly and weekly gates (E2E, k6, ZAP, mutation testing) | [Test strategy §4.1](../testing/test-strategy.md#41-gates) |

The gates each stage must pass are defined in the [test strategy §4](../testing/test-strategy.md#4-quality-gates-per-pipeline-stage).
