# Runbooks

**Document type:** Index of the operational runbooks
**Last updated:** 2026-12-05

What to do when CareBridge v2 misbehaves, on the two places it runs:

- **Locally**, the whole stack under the Aspire AppHost (`aspire run`, or `aspire start` in the background): the
  Aspire dashboard and CLI, the PostgreSQL container, the Service Bus emulator, Keycloak and Mailpit. The local
  diagnosis and verification commands were run against that stack during the
  [2026-12-05 game day](game-days/2026-12-05-insights-database-unavailable.md), the dead-letter tool in #92.
- **In Azure Container Apps**, as the templates in [`infra/azure`](../../infra/azure) describe it: `az containerapp`,
  Azure Monitor (Application Insights, Log Analytics, the SLO alerts and the operations workbook). CareBridge is
  **never deployed to Azure** from this repository ([Azure landing zone](../deployment/azure.md#a-reference-not-a-deployment)),
  so the Azure steps are documented, not exercised. They are marked *Azure only* and use placeholders
  (`<env>`, `<rg>`, `<workspace-id>`).

## The runbooks

| Runbook | Use it when |
|---|---|
| [Incident response](incident-response.md) | Anything pages or looks wrong and you do not yet know what: severities, the first ten minutes, the toolbox (where to look locally and in Azure), communication, the post-incident review |
| [Service degradation](service-degradation.md) | An SLO burn-rate alert fires, or one service is slow, failing or answering 503: the BFF's circuit breaker, a context that is down, its database, the broker, a backlog |
| [High alert volume](high-alert-volume.md) | The monitoring context raises far more clinical alerts than usual: a feed flood, a rule change, de-duplication bypassed |
| [Dead-letter replay](dead-letter-replay.md) | A context has dead letters (a dead-letter alert fired, `messaging-dead-letters` is `Degraded`, the gauge is above 0): find, fix, replay or purge |
| [Deployment rollback](deployment-rollback.md) | A deployment made things worse: put the previous revisions back, then fix forward |

## Alert or symptom to runbook

| Signal | Where it shows | Runbook |
|---|---|---|
| `cb-<env>-slo-availability-fast-burn` (severity 1), `-medium-burn` (2), `-slow-burn` (3) | Azure Monitor alert, e-mail to the action group `cb-<env>-ag-ops` | [Service degradation](service-degradation.md); a fast burn right after a deployment: [deployment rollback](deployment-rollback.md) |
| `cb-<env>-slo-latency-fast-burn` (1), `-medium-burn` (2), `-slow-burn` (3) | Same | [Service degradation](service-degradation.md) |
| Availability test `cb-<env>-webtest-bff` failing | Application Insights > Availability; the workbook | [Service degradation](service-degradation.md) |
| The BFF answers `503` "Service temporarily unavailable" with `Retry-After`, or logs "The `<context>` context is failing: its circuit is open" | The SPA's error banner; the BFF's structured logs | [Service degradation](service-degradation.md#the-bffs-circuit-breaker-is-open) |
| A resource is not `Running`/`Healthy` | Aspire dashboard, `aspire describe` | [Service degradation](service-degradation.md) |
| `cb-<env>-wolverine-dead-letters` (severity 3): a context's `wolverine_dead_letters` table has rows | Azure Monitor alert, e-mail to `cb-<env>-ag-ops`; its search results name the context | [Dead-letter replay](dead-letter-replay.md) |
| `cb-<env>-servicebus-dead-letters` (severity 3): a topic's native dead-letter sub-queue holds messages | Same; the alert names the topic | [Dead-letter replay](dead-letter-replay.md) |
| `messaging-dead-letters` `Degraded`, `carebridge.messaging.dead_letters` > 0, "dead letters grew" warnings | Dashboard health and Metrics; workbook *Messaging health* | [Dead-letter replay](dead-letter-replay.md) |
| `carebridge.alerts.raised` many times its usual rate; coordinators flooded | Dashboard Metrics; workbook *Alerts raised by severity* | [High alert volume](high-alert-volume.md) |
| A failed `Deploy` run (it rolled back), or errors starting at a deployment | GitHub Actions; the workbook | [Deployment rollback](deployment-rollback.md) |
| Budget notification at 50, 80 or 100 % | E-mail from `cb-<env>-budget` | Not an incident: [cost guardrails](../deployment/azure.md#cost-guardrails-97) |

Dead letters alert in Azure since #278, the follow-up of the
[2026-12-05 game day](game-days/2026-12-05-insights-database-unavailable.md#follow-ups): one rule on each context's
`wolverine_dead_letters` table (it sees a context only while it runs) and one on the broker's dead-letter sub-queues
(it sees a context that is down or scaled to zero), both every 15 minutes
([dead-letter alerts](../architecture/05-quality-attributes.md#dead-letter-alerts)). The audit chain's `broken` outcome
and dropped access-audit events still have **no alert rule**: they are charted in the workbook, and locally they show
as a `Degraded` health check or a metric. Look at them, and at the dead-letter panel, during every incident
([incident response](incident-response.md#the-first-ten-minutes)).

## Conventions

- **Times are UTC** in every timeline and record.
- **No PHI, no secrets.** Never copy payloads, patient references, connection strings or passwords into tickets, chats,
  incident records or these documents. Connection strings are read into variables without echoing them
  (`read -rs`); record message ids, event types, counts and trace ids instead.
- **Synthetic data only** (ADR-010). Local runs use throwaway containers when you can
  (`--AppHost:PersistData=false`).
- **Commands are copied, not retyped**: each runbook names the resource names it uses. The resource names locally are
  the Aspire names (`bff`, `care-management`, `monitoring`, `coordination`, `notifications`, `audit`, `insights`,
  `<context>-db`, `postgres`, `messaging`, `keycloak`, `mailpit`, `device-simulator`); in Azure the container apps have
  the same names, in the resource group `cb-<env>-rg` ([naming](../deployment/azure.md#naming-and-tags)).
- Every runbook ends with **verification**: no event loss (counts agree between producer and consumers) and dead
  letters at 0, not just "the error is gone".

## Game days

A game day injects one realistic failure into the local stack while it carries load, follows the matching runbook step
by step, and fixes the runbook where reality differed. Records live in [`game-days/`](game-days/):

| Date | Failure | Runbook exercised |
|---|---|---|
| [2026-12-05](game-days/2026-12-05-insights-database-unavailable.md) | The insights database stops accepting connections while the device feed and the operations dashboard run | [Service degradation](service-degradation.md) |

Start a new one from the [template](game-days/TEMPLATE.md).

## Related

- [Observability](../architecture/observability.md): the signals, the Azure Monitor pieces, the metric catalog.
- [Quality attributes](../architecture/05-quality-attributes.md): the SLOs, the burn-rate alerts, the performance budgets.
- [Messaging](../developer/messaging.md): outbox, inbox, the error policy, dead letters.
- [Azure landing zone](../deployment/azure.md) and [CI/CD](../deployment/ci-cd.md#rollback): the deploy workflow, rollback, spin-up and teardown.
