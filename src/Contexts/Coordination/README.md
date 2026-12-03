# Coordination

The coordination bounded context ([ADR-014](../../../docs/decisions/014-right-sized-service-decomposition.md)): the
coordinators' tasks and the patients' appointments (M5). It will replace the v0.6 Task Service and Appointment Service.

The context is built **contracts-first**. Care-management consumes `task-completed` and `appointment-completed` since
[#65](https://github.com/artemsemdev/CareBridge/issues/65), before coordination itself exists. The producer owns an
event's contract ([event contract policy](../../../docs/architecture/event-contract-policy.md)), so the two events live
in coordination's own Contracts project from the start, not in the consumer and not in a shared project that both would
have to own.

| Project | What it holds | Status |
|---------|---------------|--------|
| `Coordination.Contracts` | The integration events other contexts consume. The only project they may reference. | `TaskCompleted` and `AppointmentCompleted` ([#65](https://github.com/artemsemdev/CareBridge/issues/65)) |
| `Coordination.Domain` | Tasks, appointments and their state machines. | [#77](https://github.com/artemsemdev/CareBridge/issues/77), [#78](https://github.com/artemsemdev/CareBridge/issues/78) |
| `Coordination.Api` | The host; publishes the events below through the outbox. | [#77](https://github.com/artemsemdev/CareBridge/issues/77), [#78](https://github.com/artemsemdev/CareBridge/issues/78) |

## Events

| Event | Payload | Consumed by |
|---|---|---|
| `carebridge.coordination.task-completed` v1 | `taskId`, `caseId`, `completedByUserId`, `completedAt`, `alertId`?, `milestoneId`? | care-management: completes the milestone ([CareManagement README](../CareManagement/README.md#integration-events)) |
| `carebridge.coordination.appointment-completed` v1 | `appointmentId`, `caseId`, `appointmentType` (`FollowUp`, `LabWork`, `Specialist`), `completedAt`, `milestoneId`? | care-management: completes the milestone |

`milestoneId` links a task or an appointment to the care-plan milestone it fulfils; most tasks have none. The schemas are
in [contracts/events](../../../contracts/events/README.md), checked by `tests/Contracts.Tests` like every other event:
the shape is committed now, so #77 and #78 must publish exactly these types, or bump the version. The AppHost already
declares both topics with care-management's subscription.

Until the Domain and Api projects exist, `SolutionLayoutTests.ContextsUnderConstruction` in `tests/Architecture.Tests`
lists the context as started with its Contracts layer
([solution structure, section 5](../../../docs/developer/solution-structure.md#5-architecture-tests)).
