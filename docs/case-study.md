# Case study: CareBridge v0.6 → v2

| | |
|---|---|
| **Document type** | Case study |
| **Status** | Written during M8 · Portfolio Launch, before `v2.0.0` ([#109](https://github.com/artemsemdev/CareBridge/issues/109)); delivery and what is left updated for M9 and `v2.1.0` |
| **Last updated** | 2026-12-06 |
| **Numbers as of** | `master` at `05761c4`–`175a726`, 2026-12-05; each number names its source |

**In short.** I reviewed my own portfolio project and found that its documentation described a system that did not
exist: AKS, Cosmos DB, FHIR, Key Vault and CI/CD on paper, while the code had no authentication, an in-memory "immutable"
audit log, best-effort messaging that lost events, and a runtime out of support. I wrote down 23 findings, made ten
architecture decisions as ADRs, and rewrote the system as a strangler fig on trunk: one bounded context at a time,
each cutover deleting the legacy code it replaced, a pre-release per milestone. The result is six event-driven bounded
contexts and a BFF on .NET 11 and Aspire, where each claim in the docs points to the code or the test that backs it.

CareBridge is a solo project on synthetic data ([ADR-010](decisions/010-synthetic-data-only.md)). It has never been
deployed to Azure: the Azure templates are a reference ([Azure landing zone](deployment/azure.md#a-reference-not-a-deployment)),
so every cost below is an estimate, not a bill.

---

## 1. Context: what v0.6 was

CareBridge coordinates the first 30 days after a hospital discharge: a discharge opens a case, the case gets a care plan
with time-boxed milestones, home readings are checked against rules, and a rule hit becomes an alert, a task and a
notification ([domain overview](product/domain-overview.md)).

v0.6 was built from 2026-03-27 to 2026-04-02 and frozen at the tag
[`v0.6-legacy`](https://github.com/artemsemdev/CareBridge/releases/tag/v0.6-legacy) (commit `d4c3d62`). Its inventory
([rewrite plan §2.1](v2/rewrite-plan.md#21-inventory)):

- 9 ASP.NET Core Minimal API services and a hand-written gateway on .NET 9, EF Core on SQL Server, RabbitMQ through a
  hand-rolled publisher and consumer;
- a React 19 SPA with 6 pages;
- 140 unit tests in 7 projects, and no integration, contract, E2E or frontend tests;
- no CI, no Dockerfiles, no infrastructure as code: `docker-compose.yml` for SQL Server, RabbitMQ and Azurite, then
  10 `dotnet run` terminals;
- more than 6,000 lines of documentation: a PRD, personas, workflows, NFRs, 12 ADRs, runbooks and delivery plans, kept
  in the [v0.6 archive](archive/v0.6/README.md).

The product framing was good, and so were parts of the domain: the event vocabulary, database per service, cursor
pagination, ProblemDetails, the threshold rules and the audit mapping. Their test cases were carried into v2 as
acceptance catalogs ([test strategy §9](testing/test-strategy.md#9-legacy-test-migration)).

![CareBridge v0.6 as-is architecture: the SPA, mock authentication, the hand-rolled gateway, nine services with their SQL Server databases and two in-memory stores, the RabbitMQ exchange and Azurite, with the problem spots marked by finding id](images/legacy/v0.6-architecture.png)

*The v0.6 baseline, drawn from the code at `0296234`, with the findings marked
([interactive diagram](diagrams/legacy/v0.6-architecture.architecture.html),
[what each mark means](diagrams/README.md#legacy-baseline-v06)).*

---

## 2. Problems found

On 2026-12-02 I assessed v0.6 against its own documentation and wrote 23 findings, each with its evidence in the code
([rewrite plan §2.3](v2/rewrite-plan.md#23-findings)). Six were high severity. Grouped by theme, with what v2 did about
each:

### The docs described a system that did not exist

| # | Finding | What v2 did |
|---|---|---|
| F16 | The architecture docs and the GitHub description promised Azure, AKS, Cosmos DB and FHIR; none of it existed. | The v0.6 docs are [archived](archive/v0.6/README.md). The [v2 architecture docs](architecture/README.md) cite the files they describe, the endpoint and event tables are generated from the code and checked in CI, and the [Azure docs](deployment/azure.md#a-reference-not-a-deployment) state that the templates are a reference, never deployed. |
| F17 | Compliance comments (`// PHI:`, `// HIPAA …`) on nearly every endpoint, and a 338-line catalog of them: noise, not controls. | Deleted at the last cutover ([#89](https://github.com/artemsemdev/CareBridge/issues/89)). The controls are code and tests: the [PHI policy](architecture/event-contract-policy.md#4-phi-policy) of the event contracts, the [authorization matrix](testing/test-strategy.md#3-test-type-matrix), the [audit log](architecture/audit-log.md). |
| F22 | No topics, no homepage, an overclaiming description; no roadmap, changelog, releases or screenshots. | [ROADMAP.md](../ROADMAP.md), a [CHANGELOG](../CHANGELOG.md) written by release-please, a [release](https://github.com/artemsemdev/CareBridge/releases) per milestone, and the repository card and README rewritten in [#107](https://github.com/artemsemdev/CareBridge/issues/107) from [positioning](positioning.md). |

### Security and privacy were claimed, not enforced

| # | Finding | What v2 did |
|---|---|---|
| F2 | No authentication: the gateway injected a mock coordinator, and no service called `AddAuthentication`. | An OIDC backend-for-frontend with a server-side session; every context validates a JWT for its own audience; an authorization-matrix test covers every endpoint for every persona ([ADR-018](decisions/018-identity-oidc-bff.md), [identity](architecture/identity.md)). |
| F6 | A tracked `.env.example` held a concrete SQL Server password. | Removed; local credentials are generated Aspire parameters in user secrets; gitleaks runs before every commit and on every pull request ([secret scan report](security/secret-scan-2026-12.md)). |
| F10 | `CaseCreated` broadcast the patient name and diagnosis to every subscriber. | Events carry identifiers and codes only, and a contract test walks every event payload for PHI ([event contract policy §4](architecture/event-contract-policy.md#4-phi-policy)). |
| F21 | `master` had no protection; Dependabot security updates were off. | A ruleset: pull requests only, squash merges, linear history, resolved conversations, no force pushes, and CodeQL with no high alerts; Dependabot for NuGet, npm, GitHub Actions, Docker, dev containers and pip. |

### Reliability depended on nothing going wrong

| # | Finding | What v2 did |
|---|---|---|
| F3 | A failing message was requeued forever; no dead-letter queue. | Wolverine retries, then dead-letters; a monitor, alerts, a replay tool and a [runbook](runbooks/dead-letter-replay.md). |
| F4 | Commit to the database, then publish best-effort and swallow the failure: lost events. | A transactional outbox and a durable inbox in each context's PostgreSQL database ([ADR-016](decisions/016-messaging-wolverine-outbox.md)). |
| F5 | The "immutable" audit trail and the dashboard's read models lived in memory. | An append-only, SHA-256 hash-chained [audit log](architecture/audit-log.md); persistent insights projections that rebuild from an event archive. |
| F7 | The RabbitMQ publisher blocked on async code in its constructor, shared one channel and never reconnected. | Deleted with RabbitMQ; Wolverine's Azure Service Bus transport replaces it. |
| F8 | Only a correlation id crossed the bus, so every trace broke at the first async hop. | W3C trace context flows through HTTP and messages; one reading's trace spans all six contexts ([trace waterfall](architecture/05-quality-attributes.md#trace-waterfall)). |

### The architecture was a distributed monolith in places

| # | Finding | What v2 did |
|---|---|---|
| F9 | Care Plan called Care-Gap over HTTP inside an event handler, and Care-Gap polled Care Plan every 15 minutes. | Services that always change together were merged ([ADR-014](decisions/014-right-sized-service-decomposition.md)); contexts talk through events only, and an architecture test fails the build on an HTTP or gRPC client between contexts. |
| F11 | Case status accepted any transition. | Aggregates with explicit state machines; an invalid transition returns 409. |
| F12 | All logic in 200–300-line `Program.cs` files, anemic entities, no OpenAPI. | Vertical slices per feature, an OpenAPI document per context under snapshot test, and typed SPA clients generated from it. |
| F13 | The hand-rolled gateway forced `application/json` and dropped `Location` and `ETag`. | YARP inside the BFF. |
| F18 | A 680-line `CaseDetailPage`, hand-copied DTOs, a fetch wrapper that discarded ProblemDetails, no frontend tests. | The SPA was rebuilt in feature folders per context ([section 6](#6-before-and-after-the-spa-architecture-diagnosis)). |

### Nothing checked the work

| # | Finding | What v2 did |
|---|---|---|
| F1 | .NET 9 out of support since 2026-11-10, in all 20 projects. | .NET 11, pinned in `global.json`, with a version support policy ([ADR-015](decisions/015-technology-stack-and-version-policy.md)). |
| F14 | No integration, contract, E2E or frontend tests; ADR-011 (Playwright) accepted but never implemented. | 18 test types, each with a tool, a location and a gate ([ADR-019](decisions/019-test-strategy-and-quality-gates.md), [section 7](#7-metrics)). |
| F15 | No CI/CD at all, despite a CI/CD document. | [GitHub Actions](deployment/ci-cd.md): build, tests, coverage, security scans, signed container images, Bicep generated from the AppHost and checked for drift. |
| F19 | Package versions duplicated across 20 project files. | Central package management and NuGet lock files. |
| F20 | Compose plus 10 `dotnet run` terminals and a sourced `.env`. | One `aspire run` ([local development](developer/local-development.md)). |
| F23 | Only bug and feature issue forms, no project board, no status or priority labels. | Task and documentation forms, `priority:*`, `size:*`, `area:*` and `ctx:*` labels, and the project board. |

---

## 3. Decisions

Each v2 decision is an ADR with the alternatives it rejected. One line each on the trade-off:

| ADR | Decision | The trade-off |
|---|---|---|
| [013](decisions/013-strangler-fig-rewrite.md) | Incremental strangler-fig rewrite on trunk | Chosen over a big-bang `v2` branch, which would have shown nothing for months and ended in an unreviewable merge. The price: both stacks ran side by side in the AppHost, and each cutover shipped with written known limitations until the last one. |
| [014](decisions/014-right-sized-service-decomposition.md) | 9 services and a gateway become 6 bounded contexts and a BFF | Fewer, larger services: Case and Care Plan, Observation and Care-Gap, Task and Appointment change together, so they merged. That removes the synchronous coupling of F9 and about 40 % of the per-deployable overhead; the rule is that only the BFF calls a context synchronously. |
| [015](decisions/015-technology-stack-and-version-policy.md) | .NET 11, PostgreSQL, React; no commercially licensed core libraries | .NET 11 (STS) ends support on the same day as .NET 10 LTS, so LTS bought nothing; .NET 10 stays the fallback. PostgreSQL replaces both SQL Server and Cosmos DB. MediatR and MassTransit v9 are out because of their license changes. |
| [016](decisions/016-messaging-wolverine-outbox.md) | Wolverine with a transactional outbox and inbox over Azure Service Bus | A dependency on Wolverine's runtime model, limited by a thin `IIntegrationEventPublisher` seam and contract tests, instead of owning a hand-rolled outbox: exactly the kind of code that failed in v0.6. |
| [017](decisions/017-azure-container-apps-hosting.md) | Azure Container Apps through `aspire deploy`; AKS deferred | v0.6's AKS design was estimated at $240–300 a month plus cluster operations for one maintainer. Container Apps scale to zero: ≈ $63–116 a month for the demo, budget $120. Kubernetes depth moved to the stretch milestone M9: a Helm chart generated from the AppHost and smoke-tested on kind in CI. |
| [018](decisions/018-identity-oidc-bff.md) | OIDC BFF with cookie sessions; Keycloak locally, Entra External ID in Azure; JWT validation in every context | No token ever reaches the browser, at the cost of a stateful BFF. Duende BFF was rejected for its license, tokens in the SPA for their exposure to script, mTLS-only trust because it proves the workload, not the user. |
| [019](decisions/019-test-strategy-and-quality-gates.md) | 18 test types, each with a tool and a gate; 80 % line coverage on the domain plus a mutation score | "Useful coverage plus mutation score" instead of a 100 % mandate, which mostly buys tests of trivial code. |
| [020](decisions/020-live-updates-signalr-in-the-bff.md) | SignalR self-hosted in the BFF, fed by a non-durable subscription | Pushes carry ids only and may be lost (the SPA re-reads through the APIs), and the BFF is capped at one replica. Azure SignalR Service would lift the cap but costs a Standard unit and changes nothing a reviewer can see. |
| [021](decisions/021-documentation-site-zensical.md) | Zensical on GitHub Pages | Material for MkDocs is in maintenance mode; Zensical keeps its theme with an active upstream, at the cost of a staging script that rewrites GitHub-only links before the build. |
| [022](decisions/022-fhir-r4-facade-with-the-firely-sdk.md) | A FHIR R4 facade in each context with the Firely SDK, no FHIR store (supersedes ADR-003's Azure Health Data Services) | A discharge Bundle reuses the REST intake's use case and three contexts export their own data, so there is no second copy of patient data and nothing to deploy; the price is a facade, not a FHIR server: one search, no `Patient` resource, no SMART on FHIR. |

---

## 4. How it was delivered

![Rewrite roadmap v0.6 to v2.1: the v0.6-legacy tag, M0 to M7 with their alpha releases, the four strangler-fig cutovers, M8 released as v2.0.0 and M9 as v2.1.0](images/delivery/rewrite-roadmap.png)

*Observed from git tags, commits and GitHub milestones ([interactive timeline](diagrams/delivery/rewrite-roadmap.timeline.html),
[dark theme](images/delivery/rewrite-roadmap-dark.png)).*

**Plan first.** M0 produced the assessment, the [positioning](positioning.md), ADR-013 to ADR-019, the
[test strategy](testing/test-strategy.md), the `master` ruleset, the baseline diagrams and a time-boxed messaging spike,
before any v2 code. The scope then became GitHub issues: one program issue
([#10](https://github.com/artemsemdev/CareBridge/issues/10)), one epic per milestone, and every work item with context,
scope, acceptance criteria, dependencies, a size and a priority ([rewrite plan §8](v2/rewrite-plan.md#8-scope-of-work)).

**Walking skeleton before domain work.** M1 built the platform beside the running v0.6 services (the Aspire AppHost
orchestrated both, [#148](https://github.com/artemsemdev/CareBridge/issues/148)); M2 proved sign-in, the BFF, the SPA
shell, the test harnesses and the Azure templates end to end before the first context was rewritten.

**One context at a time, each ending in deletion.** Each context milestone ended with a cutover issue that routed the
BFF to the new context and deleted the legacy services, tests, databases and pages it replaced
([rewrite plan §4](v2/rewrite-plan.md#4-migration-strategy)):

| Milestone | Closed issues | Release | Cutover |
|---|---:|---|---|
| M0 · Discovery & Decisions | 15 | none (the baseline tag `v0.6-legacy`) | — |
| M1 · Platform Foundation | 18 | [`v2.0.0-alpha.1`](https://github.com/artemsemdev/CareBridge/releases/tag/v2.0.0-alpha.1) | — |
| M2 · Walking Skeleton | 14 | [`v2.0.0-alpha.2`](https://github.com/artemsemdev/CareBridge/releases/tag/v2.0.0-alpha.2) | — |
| M3 · Care Management | 15 | [`v2.0.0-alpha.3`](https://github.com/artemsemdev/CareBridge/releases/tag/v2.0.0-alpha.3) | [#68](https://github.com/artemsemdev/CareBridge/issues/68): Case and Care Plan services deleted |
| M4 · Monitoring & Care Gaps | 11 | [`v2.0.0-alpha.4`](https://github.com/artemsemdev/CareBridge/releases/tag/v2.0.0-alpha.4) | [#76](https://github.com/artemsemdev/CareBridge/issues/76): Observation service and Care-Gap engine deleted |
| M5 · Coordination & Notifications | 8 | [`v2.0.0-alpha.5`](https://github.com/artemsemdev/CareBridge/releases/tag/v2.0.0-alpha.5) | [#83](https://github.com/artemsemdev/CareBridge/issues/83): Task, Appointment and Notification services and SQL Server deleted |
| M6 · Audit & Insights | 7 | [`v2.0.0-alpha.6`](https://github.com/artemsemdev/CareBridge/releases/tag/v2.0.0-alpha.6) | [#89](https://github.com/artemsemdev/CareBridge/issues/89): Audit and Reporting services, the gateway, the shared libraries, the legacy SPA, RabbitMQ and Compose deleted |
| M7 · Production Hardening | 17 | [`v2.0.0-alpha.7`](https://github.com/artemsemdev/CareBridge/releases/tag/v2.0.0-alpha.7) | — |
| M8 · Portfolio Launch | 17 | [`v2.0.0`](https://github.com/artemsemdev/CareBridge/releases/tag/v2.0.0) | — |
| M9 · Stretch: Interoperability & Kubernetes | 4 | [`v2.1.0`](https://github.com/artemsemdev/CareBridge/releases/tag/v2.1.0) | — |

*Issue counts from the [GitHub milestones](https://github.com/artemsemdev/CareBridge/milestones) on 2026-12-06, epics
included.* After #89 the solution holds only v2 projects, and an architecture test fails if a legacy project comes back.

**Small changes, checked on every pull request.** One issue, one short-lived branch, one squash-merged pull request with
a Conventional Commit title (145 commits on `master` between `v0.6-legacy` and 2026-12-05). Every pull request runs the
[CI jobs](deployment/ci-cd.md): a Release build with warnings as errors, format and lint, the .NET test suites, the SPA's
tests with their coverage gates, visual regression, the E2E smoke tests, the generated-Bicep drift check, and CodeQL,
dependency review, gitleaks and Trivy. Releases are cut by release-please with known limitations in their notes
([template](https://github.com/artemsemdev/CareBridge/blob/master/.github/release-notes-template.md)).

**Forecast against actual.** The plan sized the work at about 144 ideal days and forecast `v2.0.0` for 2027-08-20 at
about 4 focused days a week ([rewrite plan §5](v2/rewrite-plan.md#5-delivery-plan)). M0 to M8 actually closed
between 2026-12-02 and 2026-12-05, and the stretch milestone M9 on 2026-12-06. The forecast was never re-baselined
because the work outran it; the milestone due dates on GitHub are still the original ones.

---

## 5. Before and after: the architecture

**Before** (v0.6, [interactive](diagrams/legacy/v0.6-architecture.architecture.html)): the diagram in
[section 1](#1-context-what-v06-was). Ten deployables, synchronous calls inside event flows, mock authentication,
in-memory audit and read models, best-effort publishing to RabbitMQ.

**After** (v2, [interactive](diagrams/architecture/containers.architecture.html)):

![CareBridge v2 containers: the browser talks only to the BFF; the BFF proxies to six context APIs; each context owns a database on a shared PostgreSQL server; the contexts exchange integration events through Azure Service Bus](images/architecture/containers.png)

The browser talks only to the BFF, which holds the session and proxies `/api/{context}/...` with a token per audience.
Six contexts each own one PostgreSQL database and exchange integration events through the outbox and Service Bus; no
context calls another ([02 · Containers](architecture/02-containers.md)). A guided three-minute story of this diagram is
in the [diagrams](diagrams/README.md#story-video).

---

## 6. Before and after: the SPA Architecture Diagnosis

Archify's Code Analysis does not read C#, so the .NET boundaries are enforced by ArchUnitNET tests instead, and the
diagnosis runs on the SPA. Both runs used the same analyzer, TypeScript adapter, configuration and six rules
([method and full report](diagrams/README.md#spa-architecture-diagnosis-before-and-after)). The "production code"
column leaves out generated clients, stories, test fakes and tooling.

| Measure | v0.6 `src/web/carebridge-ui` (`0296234`) | v2 `src/Frontend`, whole report (`21003e1`) | v2 production code only |
|---|---|---|---|
| Files analyzed | 16 | 424 | 289 |
| Source lines | 2,455 | 48,639 | 25,394 |
| Functions | 105 | 1,577 | 952 |
| Findings | 6: 0 errors, 1 warning, 5 info | 28: 1 error, 7 warnings, 20 info | — |
| Import cycles (file level) | 0 | 0 | 0 |
| Module cycles | 0 | 1 (through `routeTree.gen.ts` and stories) | — |
| Largest module's share of lines | `src/pages` 67% | `src/features` 52%, `src/shared` 41% | `src/features` 68%, in 6 context folders; the largest, monitoring, 19% |
| Strongest module edge | pages → api, 12 imports | features → shared, 408 imports | — |
| Highest function complexity | 24, `CaseDetailPage` (237 lines) | 28, `AuditApiFake.list` (a test fake) | 18, the alert queue's keyboard shortcuts |
| Functions at complexity 15 or more | 4 of 105 (3.8%) | 18 of 1,577 (1.1%) | 9 of 952 (0.9%) |
| Mean file size | 153 lines | 115 lines | 88 lines |
| Case detail page | 680-line file, complexity 24, 237-line component | — | 209-line file, complexity 11, 151-line component |

What changed: the complexity hotspot moved out of the screens and into test code; concentration is split across six
bounded-context folders, each with its own API hooks over a generated client; pages no longer call a hand-written client
directly. The one module cycle is a package-level loop created by the router's generated file, not a runtime import
cycle. The SPA grew about tenfold in production lines while the mean file shrank from 153 to 88 lines.

| v0.6 | v2 |
|---|---|
| [![Archify Code Analysis of the v0.6 SPA](images/legacy/v0.6-spa-diagnosis.png)](diagrams/legacy/v0.6-spa-diagnosis.html) | [![Archify Code Analysis of the v2 SPA](images/delivery/v2-spa-diagnosis.png)](diagrams/delivery/v2-spa-diagnosis.html) |

---

## 7. Metrics

Every number below names where it comes from. Where v0.6 had nothing to measure, the cell says so.

| Measure | v0.6 | v2 | Source |
|---|---|---|---|
| Long-running services | **10**: 9 services and a gateway | **7**: 6 context APIs and the BFF, plus a migrator job per database that runs and exits | [v0.6 service catalog](archive/v0.6/architecture/service-catalog.md), [`AppHost.cs`](../src/AppHost/CareBridge.AppHost/AppHost.cs), [02 · Containers](architecture/02-containers.md) |
| Synchronous calls between services | 2 inside event flows (F9) | 0; an architecture test fails the build on one | [`tests/Architecture.Tests`](../tests/Architecture.Tests) |
| Test types | **1** (unit) | **18** defined: 14 run on every pull request, 2 on demand (k6 performance, mutation), and 2 need a deployment and so never run here (post-deploy smoke, synthetic monitoring) | [Test-type matrix](testing/test-strategy.md#3-test-type-matrix) |
| Automated tests | 140 unit tests in 7 projects | About 5,800 in the pull-request gate: 3,860 .NET tests, 1,101 Vitest unit and component tests, 450 Storybook story tests, 73 visual regression and 310 accessibility tests in Playwright, 7 E2E smoke tests | CI run [47530956608](https://github.com/artemsemdev/CareBridge/actions/runs/47530956608) on `05761c4`: the TRX files and job logs |
| Line coverage | Not measured (no coverage tooling, no CI) | Domain projects 98.7–99.8 % per context (gate 80 %); SPA 95.2 % of `src` (gate 60 %) and 97.4 % of `src/features` (gate 70 %); the whole merged .NET report 60.9 %, reported, not gated | The same run's `coverage-report` and `web-coverage` artifacts; [targets](testing/test-strategy.md#42-coverage-and-mutation-targets) |
| Mutation score | Not measured | 83.2 % of 1,924 mutants across the six domain projects; each at least 77 % (gate 60 %) | [Mutation testing](testing/test-strategy.md#45-mutation-testing) |
| CI duration | No CI | `ci.yml` median 18.0 min wall clock over the last 30 successful runs on `master` (12.5–55.7 min, queueing included); the Release build job about 2 min; the longest job, the integration tests, 12–15 min | `gh run list` and `gh run view --json jobs`, runs of 2026-12-04 and 2026-12-05 |
| Build time | Not measured | Not compared: v0.6 had no CI, and timing a .NET 9 build today would not be a fair baseline | — |
| Performance | NFR targets only, never measured | On one 4-vCPU GitHub runner running the whole stack and k6: 200 observations/s sustained with 0 % errors, ingestion p95 41 ms (budget 200), dashboard p95 23 ms (300), case list p95 13 ms (200), abnormal reading to its alert p95 62 ms (30 s) | [05 · Quality attributes, Measured](architecture/05-quality-attributes.md#measured) |
| One reading, end to end | Not traceable across the bus (F8) | One trace of 874 ms from the reading to the last projection; the alert reaches the coordinator's browser at 369 ms; most of the time is the Service Bus emulator's hops, about 350 ms each | [Trace waterfall](architecture/05-quality-attributes.md#the-waterfall-diagram) |
| Security | No authentication (F2), a committed credential (F6) | OWASP ASVS 5.0 level 2 self-assessment: of 191 applicable requirements, 148 met, 32 partially met, 11 not met by accepted decision; an authenticated ZAP baseline scan with no High finding; a STRIDE threat model | [ASVS L2](security/asvs-l2.md), [threat model](security/threat-model.md#7-zap-baseline-scan) |
| Monthly cost of the demo | AKS estimated at $240–300 (a design, never built) | Container Apps estimated at ≈ $63–116, budget alert at $120 | [ADR-017](decisions/017-azure-container-apps-hosting.md#connection-budget-272). Both are estimates from list prices; neither was ever deployed. |

The alert-latency waterfall behind the "one reading" row:

[![Waterfall of one abnormal reading: monitoring, the alert, the task, the notifications, the projections and the SignalR pushes](images/delivery/alert-latency.png)](diagrams/delivery/alert-latency.waterfall.html)

---

## 8. What I'd do differently, and what is left

**What I'd do differently.**

- **Instrument every hop before measuring.** The BFF's live-update relay is a plain Service Bus processor whose spans
  are not exported, so the waterfall had to use the times the browser observed for the last step
  ([#301](https://github.com/artemsemdev/CareBridge/issues/301), open).
- **Test the measuring instrument.** Until [#286](https://github.com/artemsemdev/CareBridge/issues/286) the k6 alert
  probe measured an older alert of its case: 13 of 19 probes had negative latencies that were clamped to 0 ms. Every
  alert number before the fix was biased, and the probe now fails on a negative value.
- **Find the local broker's limits early.** The Service Bus emulator allows 10 AMQP connections, which cost lost
  subscriptions until each context held exactly one; and it throttles its whole namespace at about 60 to 80 messages a
  second, an undocumented limit that had to be measured, so cross-context latency under load measures the emulator, not
  CareBridge ([#287](https://github.com/artemsemdev/CareBridge/issues/287),
  [measurements](architecture/05-quality-attributes.md#the-service-bus-emulators-ceiling)).
- **Re-baseline the forecast.** The plan said to re-baseline after M1 and I did not; the milestone due dates in 2027 no
  longer say anything about the work.

**What is left.**

- **Not deployed, by design.** The Bicep, the deploy workflow and the scripts are verified locally and in CI, never
  against a real subscription, so the SLO alerts and workbook queries have not run on real telemetry
  ([not verified against real Azure](deployment/azure.md#not-verified-against-real-azure)).
- **WCAG 2.2 AA is partial** until the manual screen-reader checklist is run
  ([conformance statement](accessibility.md#conformance-statement)).
- **Security is self-assessed**: no active ZAP scan, no external penetration test; 32 ASVS requirements are partially met.
- **One BFF replica** carries the live updates and the case-read audit buffer, so a BFF crash can lose access-audit
  events ([ADR-020](decisions/020-live-updates-signalr-in-the-bff.md), [audit log](architecture/audit-log.md)).
- **FHIR is a facade, not a FHIR server.** M9 (`v2.1.0`) added FHIR R4 intake of a discharge Bundle and a read-only
  export of care plans, tasks and readings ([#114](https://github.com/artemsemdev/CareBridge/issues/114),
  [#115](https://github.com/artemsemdev/CareBridge/issues/115), [ADR-022](decisions/022-fhir-r4-facade-with-the-firely-sdk.md)):
  one search, by the patient of a case, a curated ICD-10-CM value set, and no SMART on FHIR scopes.
- **Kubernetes on kind only.** The Helm chart the AppHost publishes is smoke-tested on a kind cluster in CI
  ([#116](https://github.com/artemsemdev/CareBridge/issues/116)), not deployed to AKS; what AKS would change is a design
  note ([Kubernetes](deployment/kubernetes.md#what-changes-on-aks)).
- **No planned work.** M0 to M9 are closed ([ROADMAP.md](../ROADMAP.md)).

---

## Related

- [Positioning](positioning.md): the short descriptions and career blurbs that reuse this case study's facts
- [The v2 rewrite plan](v2/rewrite-plan.md): the assessment and plan as written at M0
- [Architecture](architecture/README.md), [decisions](decisions/README.md), [diagrams](diagrams/gallery.md)
- [ROADMAP.md](../ROADMAP.md) and the [releases](https://github.com/artemsemdev/CareBridge/releases)
