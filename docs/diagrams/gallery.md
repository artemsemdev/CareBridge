# Diagram gallery

Every CareBridge diagram is an [Archify](https://github.com/tt-a1i/archify) diagram: a JSON source reviewed like code,
rendered into a self-contained HTML page that you can pan and zoom, switch between a light and a dark theme, and
export. Its components link to the source files that back them, pinned to a commit. Select a preview to open the
interactive diagram; [Diagrams](README.md) explains how they are made and checked, and its [index](README.md#index)
links each source and export.

The system context, interactive:

<iframe src="architecture/system-context.architecture.html" title="CareBridge v2 system context, interactive Archify diagram" width="100%" height="640" loading="lazy" style="border: 1px solid var(--md-default-fg-color--lightest, #ccc); border-radius: 6px;"></iframe>

*[Open the system context diagram on its own page](architecture/system-context.architecture.html)*

## Architecture

| Preview | Diagram |
|---|---|
| <a href="architecture/system-context.architecture.html"><img src="../images/architecture/system-context.webp" alt="System context diagram" width="320" loading="lazy"></a> | **System context**: the four personas, the simulated home devices, the identity provider, e-mail and telemetry. [Interactive](architecture/system-context.architecture.html) · [PNG](../images/architecture/system-context.png) · [dark PNG](../images/architecture/system-context-dark.png) |
| <a href="architecture/containers.architecture.html"><img src="../images/architecture/containers.webp" alt="Containers diagram" width="320" loading="lazy"></a> | **Containers** (`aspire run`): the SPA, the BFF, the six context APIs and their databases, the Service Bus topics. [Interactive](architecture/containers.architecture.html) · [PNG](../images/architecture/containers.png) · [dark PNG](../images/architecture/containers-dark.png) |
| <a href="architecture/azure-deployment.architecture.html"><img src="../images/architecture/azure-deployment.webp" alt="Azure deployment diagram" width="320" loading="lazy"></a> | **Azure deployment topology**: the Container Apps environment and the Azure resources of the generated Bicep (a reference, never deployed). [Interactive](architecture/azure-deployment.architecture.html) · [PNG](../images/architecture/azure-deployment.png) · [dark PNG](../images/architecture/azure-deployment-dark.png) |

| <a href="architecture/containers.architecture.story.html"><img src="../images/delivery/containers-story-poster.png" alt="Guided story of the containers diagram" width="320" loading="lazy"></a> | **Guided story of the containers** (about 3 minutes): a request through the BFF, a reading becoming an alert, every context reacting, the live push. [Story](architecture/containers.architecture.story.html) |
## Runtime

| Preview | Diagram |
|---|---|
| <a href="runtime/discharge-to-care-plan.sequence.html"><img src="../images/runtime/discharge-to-care-plan.webp" alt="Discharge to care plan sequence diagram" width="320" loading="lazy"></a> | **Discharge to an active care plan**: intake through the BFF, one transaction for the data and the outbox, the relay and the subscribers. [Interactive](runtime/discharge-to-care-plan.sequence.html) · [PNG](../images/runtime/discharge-to-care-plan.png) · [dark PNG](../images/runtime/discharge-to-care-plan-dark.png) |
| <a href="runtime/observation-to-dashboard.sequence.html"><img src="../images/runtime/observation-to-dashboard.webp" alt="Observation to dashboard sequence diagram" width="320" loading="lazy"></a> | **Observation to dashboard**: ingestion, rule evaluation, alert, task, notification, projection, live push and re-read. [Interactive](runtime/observation-to-dashboard.sequence.html) · [PNG](../images/runtime/observation-to-dashboard.png) · [dark PNG](../images/runtime/observation-to-dashboard-dark.png) |
| <a href="runtime/event-choreography.dataflow.html"><img src="../images/runtime/event-choreography.webp" alt="Event choreography data-flow diagram" width="320" loading="lazy"></a> | **Event choreography**: every integration event from its publisher through its topic to its subscribers, with a PHI class per event. [Interactive](runtime/event-choreography.dataflow.html) · [PNG](../images/runtime/event-choreography.png) · [dark PNG](../images/runtime/event-choreography-dark.png) |

## Domain

| Preview | Diagram |
|---|---|
| <a href="domain/coordinator-daily-work.workflow.html"><img src="../images/domain/coordinator-daily-work.webp" alt="Coordinator daily work workflow diagram" width="320" loading="lazy"></a> | **Coordinator daily work**: Cora's loop through the SPA; the contexts' events feed her queues and inbox. [Interactive](domain/coordinator-daily-work.workflow.html) · [PNG](../images/domain/coordinator-daily-work.png) · [dark PNG](../images/domain/coordinator-daily-work-dark.png) |
| <a href="domain/case.lifecycle.html"><img src="../images/domain/case.webp" alt="Case lifecycle diagram" width="320" loading="lazy"></a> | **Case lifecycle** (care management). [Interactive](domain/case.lifecycle.html) · [PNG](../images/domain/case.png) · [dark PNG](../images/domain/case-dark.png) |
| <a href="domain/care-plan.lifecycle.html"><img src="../images/domain/care-plan.webp" alt="Care plan lifecycle diagram" width="320" loading="lazy"></a> | **Care plan and milestone lifecycle** (care management). [Interactive](domain/care-plan.lifecycle.html) · [PNG](../images/domain/care-plan.png) · [dark PNG](../images/domain/care-plan-dark.png) |
| <a href="domain/alert.lifecycle.html"><img src="../images/domain/alert.webp" alt="Alert lifecycle diagram" width="320" loading="lazy"></a> | **Alert lifecycle** (monitoring). [Interactive](domain/alert.lifecycle.html) · [PNG](../images/domain/alert.png) · [dark PNG](../images/domain/alert-dark.png) |
| <a href="domain/task.lifecycle.html"><img src="../images/domain/task.webp" alt="Task lifecycle diagram" width="320" loading="lazy"></a> | **Task lifecycle** (coordination). [Interactive](domain/task.lifecycle.html) · [PNG](../images/domain/task.png) · [dark PNG](../images/domain/task-dark.png) |
| <a href="domain/appointment.lifecycle.html"><img src="../images/domain/appointment.webp" alt="Appointment lifecycle diagram" width="320" loading="lazy"></a> | **Appointment lifecycle** (coordination). [Interactive](domain/appointment.lifecycle.html) · [PNG](../images/domain/appointment.png) · [dark PNG](../images/domain/appointment-dark.png) |
| <a href="domain/care-management.erd.html"><img src="../images/domain/care-management.webp" alt="Care management database diagram" width="320" loading="lazy"></a> | **Care management database** (entity-relationship diagram from the EF Core model). [Interactive](domain/care-management.erd.html) · [PNG](../images/domain/care-management.png) · [dark PNG](../images/domain/care-management-dark.png) |
| <a href="domain/monitoring.erd.html"><img src="../images/domain/monitoring.webp" alt="Monitoring database diagram" width="320" loading="lazy"></a> | **Monitoring database**. [Interactive](domain/monitoring.erd.html) · [PNG](../images/domain/monitoring.png) · [dark PNG](../images/domain/monitoring-dark.png) |
| <a href="domain/coordination.erd.html"><img src="../images/domain/coordination.webp" alt="Coordination database diagram" width="320" loading="lazy"></a> | **Coordination database**. [Interactive](domain/coordination.erd.html) · [PNG](../images/domain/coordination.png) · [dark PNG](../images/domain/coordination-dark.png) |
| <a href="domain/notifications.erd.html"><img src="../images/domain/notifications.webp" alt="Notifications database diagram" width="320" loading="lazy"></a> | **Notifications database**. [Interactive](domain/notifications.erd.html) · [PNG](../images/domain/notifications.png) · [dark PNG](../images/domain/notifications-dark.png) |
| <a href="domain/audit.erd.html"><img src="../images/domain/audit.webp" alt="Audit database diagram" width="320" loading="lazy"></a> | **Audit database**. [Interactive](domain/audit.erd.html) · [PNG](../images/domain/audit.png) · [dark PNG](../images/domain/audit-dark.png) |
| <a href="domain/insights.erd.html"><img src="../images/domain/insights.webp" alt="Insights database diagram" width="320" loading="lazy"></a> | **Insights database**. [Interactive](domain/insights.erd.html) · [PNG](../images/domain/insights.png) · [dark PNG](../images/domain/insights-dark.png) |

## Repository

| Preview | Diagram |
|---|---|
| <a href="repository/solution.tree.html"><img src="../images/repository/solution.webp" alt="Solution layout tree diagram" width="320" loading="lazy"></a> | **Solution layout**: the top-level folders, the projects of `src/` and the four projects of a context. [Interactive](repository/solution.tree.html) · [PNG](../images/repository/solution.png) · [dark PNG](../images/repository/solution-dark.png) |

## Delivery

| Preview | Diagram |
|---|---|
| <a href="delivery/rewrite-roadmap.timeline.html"><img src="../images/delivery/rewrite-roadmap.webp" alt="Rewrite roadmap timeline" width="320" loading="lazy"></a> | **Rewrite roadmap**: v0.6 to v2.0, the milestones, their releases and the strangler-fig cutovers. [Interactive](delivery/rewrite-roadmap.timeline.html) · [PNG](../images/delivery/rewrite-roadmap.png) · [dark PNG](../images/delivery/rewrite-roadmap-dark.png) |
| <a href="delivery/alert-latency.waterfall.html"><img src="../images/delivery/alert-latency.webp" alt="Alert latency waterfall" width="320" loading="lazy"></a> | **Alert latency**: one real trace from an abnormal reading to the live push in the browser. [Interactive](delivery/alert-latency.waterfall.html) · [PNG](../images/delivery/alert-latency.png) · [dark PNG](../images/delivery/alert-latency-dark.png) |
| <a href="delivery/v2-spa-diagnosis.html"><img src="../images/delivery/v2-spa-diagnosis.png" alt="v2 SPA architecture diagnosis" width="320" loading="lazy"></a> | **v2 SPA Architecture Diagnosis** (the "after"): Archify Code Analysis of the v2 React SPA, compared with the v0.6 baseline in [Diagrams](README.md). [Report](delivery/v2-spa-diagnosis.html) · [PNG](../images/delivery/v2-spa-diagnosis.png) |

## Legacy (v0.6)

Historical: the v0.6 code as the rewrite found it ([legacy baseline](README.md#legacy-baseline-v06)).

| Preview | Diagram |
|---|---|
| <a href="legacy/v0.6-architecture.architecture.html"><img src="../images/legacy/v0.6-architecture.png" alt="v0.6 architecture diagram" width="320" loading="lazy"></a> | **v0.6 as-is architecture** (the "before"), with the rewrite plan's findings marked. [Interactive](legacy/v0.6-architecture.architecture.html) · [PNG](../images/legacy/v0.6-architecture.png) · [dark PNG](../images/legacy/v0.6-architecture-dark.png) |
| <a href="legacy/v0.6-spa-diagnosis.html"><img src="../images/legacy/v0.6-spa-diagnosis.png" alt="v0.6 SPA architecture diagnosis" width="320" loading="lazy"></a> | **v0.6 SPA Architecture Diagnosis**: Archify Code Analysis of the v0.6 React SPA. [Report](legacy/v0.6-spa-diagnosis.html) · [PNG](../images/legacy/v0.6-spa-diagnosis.png) |
