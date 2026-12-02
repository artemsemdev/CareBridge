# ADR-013: Incremental Strangler-Fig Rewrite on Trunk

**Status:** Accepted
**Date:** 2026-12-02
**Deciders:** Solution architect
**Related:** [Rewrite plan](../v2/rewrite-plan.md), [#10 Rewrite Program](https://github.com/artemsemdev/CareBridge/issues/10)

## Context

CareBridge v0.6 (tag `v0.6-legacy`) works end-to-end, but its foundation has to be replaced:

- Every project targets .NET 9, which reached end of support on 2026-11-10.
- Its reliability and security guarantees are not enforced in code. There is no authentication; events can be lost because there is no outbox; poison messages are requeued forever; and the audit log and read models live in memory.
- The service decomposition creates synchronous coupling inside asynchronous flows.
- The documentation describes infrastructure that does not exist.

The [rewrite plan](../v2/rewrite-plan.md) lists the findings (F1–F23).

The rewrite will touch the solution layout, every service, messaging, identity, the SPA, tests and deployment. We need to decide *how* to get from v0.6 to v2 without a long period in which nothing works and nothing can be demonstrated.

Constraints:

- One maintainer, working part-time with AI-assisted implementation.
- The repository is public and doubles as a portfolio, so its history, pull requests and issues are part of what is being shown.
- All data is synthetic (ADR-010). There is no production data to preserve.

## Decision

Rewrite CareBridge **incrementally, using the strangler-fig pattern, on trunk (`master`)**:

1. **Freeze the baseline.** v0.6 is tagged `v0.6-legacy` and published as an archived pre-release.
2. **Build the v2 platform next to the legacy code.** The Aspire AppHost orchestrates both the legacy services and the new v2 services, so the application keeps working at every commit.
3. **Walking skeleton first.** Identity, the YARP BFF, the SPA shell and the Azure deployment pipeline are proven end-to-end before any domain context is rewritten.
4. **Strangle one bounded context at a time** (care-management → monitoring → coordination/notifications → audit/insights). The BFF routes requests through YARP, so each context is cut over by switching its routes.
5. **Every context milestone ends with deletion.** The cutover issue removes the corresponding legacy projects, tests, migrations, AppHost resources and UI pages. Legacy code is never left "for later".
6. **Short-lived branches and small pull requests** (one issue → one PR), squash-merged with Conventional Commit titles. Each milestone ends with a SemVer pre-release.
7. **No data migration.** Data is synthetic and the generator reseeds it. Legacy databases (SQL Server, RabbitMQ state) are discarded when their services are deleted.

## Consequences

**Positive:**

- The system is runnable and demonstrable after every merge, which suits a public portfolio repository.
- Risk is contained to one bounded context at a time, and each cutover is easy to review.
- The git history itself tells the modernization story, and the before/after evidence feeds the case study.
- Problems with platform decisions (messaging, identity, hosting) show up in the walking skeleton, before they spread across all contexts.

**Negative:**

- Running legacy and v2 code side by side temporarily raises complexity. The AppHost runs two databases (SQL Server and PostgreSQL) and two brokers (RabbitMQ and Service Bus) until milestone M6.
- The BFF must route both legacy and v2 endpoints during the transition.
- Some legacy code is upgraded to .NET 11 only to keep it running until it is deleted.

## Alternatives Considered

**Big-bang rewrite on a long-lived `v2` branch:** This would give a clean slate without coexistence concerns. It was rejected because nothing on `master` improves for months, the branch drifts, and the eventual merge is too large to review. It also hides progress from anyone looking at the repository.

**New repository:** This would cleanly separate the two versions, but it would lose issue history, stars and links, and split the portfolio story across two repositories. Rejected.

**In-place refactoring of the existing services:** This avoids coexistence, but it keeps the 9-service decomposition (see ADR-014) and its coupling. The changes needed (messaging, identity, data store, domain model) amount to a rewrite anyway, so a refactoring framing would understate the scope. Rejected.
