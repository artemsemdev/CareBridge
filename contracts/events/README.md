# contracts/events

The published JSON Schemas of the v2 integration events: one file per event type and version, named
`<type>.v<version>.schema.json`, for example `carebridge.care-management.case-opened.v1.schema.json`.

Each schema describes the event payload (the CloudEvents `data`) as it travels on the bus, in the wire format of
`IntegrationEventJson.Options` (camelCase, enums as names). It is exported from the event's C# record with the
built-in `System.Text.Json` `JsonSchemaExporter`. Do not edit these files by hand.

Events are added and exported as each context is built; the catalog with the events still planned is in
[docs/architecture/event-contract-policy.md](../../docs/architecture/event-contract-policy.md#7-planned-v2-event-catalog).

## Catalog

| Event type | Version | Producer (Contracts project) | Consumers so far |
|---|---|---|---|
| `carebridge.care-management.case-opened` | 1 | care-management (`CareManagement.Contracts`, #65) | audit (placeholder subscription), insights (#86) |
| `carebridge.care-management.case-status-changed` | 1 | care-management | audit, insights (#86) |
| `carebridge.care-management.care-plan-activated` | 1 | care-management | audit, insights (#86) |
| `carebridge.care-management.milestone-completed` | 1 | care-management | audit, insights (#86) |
| `carebridge.care-management.milestone-skipped` | 1 | care-management | audit, insights (#86) |
| `carebridge.care-management.milestone-missed` | 1 | care-management | monitoring (#71), audit, insights (#86) |
| `carebridge.coordination.task-created` | 1 | coordination (`Coordination.Contracts`, #77) | audit, insights (#86) |
| `carebridge.coordination.task-assigned` | 1 | coordination (#77) | audit, insights (#86) |
| `carebridge.coordination.task-status-changed` | 1 | coordination (#77) | audit, insights (#86) |
| `carebridge.coordination.task-completed` | 1 | coordination (contracts-first, #65; published from #77) | care-management, audit, insights (#86) |
| `carebridge.coordination.appointment-booked` | 1 | coordination (#78) | audit, insights (#86) |
| `carebridge.coordination.appointment-status-changed` | 1 | coordination (#78) | audit, insights (#86) |
| `carebridge.coordination.appointment-completed` | 1 | coordination (contracts-first, #65; published from #78) | care-management, audit, insights (#86) |
| `carebridge.coordination.appointment-missed` | 1 | coordination (#78) | notifications (#269), audit, insights (#86) |
| `carebridge.monitoring.observation-recorded` | 1 | monitoring (`Monitoring.Contracts`, #69) | audit (placeholder subscription), insights (#86) |
| `carebridge.monitoring.alert-raised` | 1 | monitoring (`Monitoring.Contracts`, #72) | coordination (#77), notifications (#80), audit, insights (#86) |
| `carebridge.monitoring.alert-acknowledged` | 1 | monitoring | audit, insights (#86) |
| `carebridge.monitoring.alert-resolved` | 1 | monitoring | audit, insights (#86) |
| `carebridge.monitoring.alert-escalated` | 1 | monitoring | notifications (#80), audit, insights (#86) |
| `carebridge.notifications.notification-sent` | 1 | notifications (`Notifications.Contracts`, #80) | audit (placeholder subscription), insights (#86) |

The consumers are the subscriptions the AppHost declares (`AddCareBridgeIntegrationEvent`); what each event carries and
why is in the producer's README ([care-management](../../src/Contexts/CareManagement/README.md#integration-events),
[coordination](../../src/Contexts/Coordination/README.md#events),
[monitoring](../../src/Contexts/Monitoring/README.md#integration-events),
[notifications](../../src/Contexts/Notifications/README.md#integration-events)).

## How the files are checked

`tests/Contracts.Tests` runs on every `dotnet test` and, for every `IIntegrationEvent` in every `*.Contracts` project
under `src/Contexts` and `src/BuildingBlocks`:

- fails if the event has no committed schema here, or if the committed schema is out of date;
- fails if the current schema **breaks** the committed one (a removed or renamed property, a type, nullability or
  format change, a new required property, a changed enum) without a version bump;
- fails if a schema here belongs to no current event version (an orphan);
- compares the schema with a Verify snapshot in `tests/Contracts.Tests/Snapshots`;
- fails if the payload could carry PHI.

## Regenerating

After adding an event, or after an **additive** change (a new optional property), export the schemas locally and
commit them together with the code change:

```bash
CAREBRIDGE_EXPORT_EVENT_SCHEMAS=true dotnet test tests/Contracts.Tests
```

This writes missing and outdated schemas and accepts their snapshots. It never writes a breaking change: declare a
new version on a new CLR type instead (see the [versioning rules](../../docs/architecture/event-contract-policy.md#3-versioning)).
On a build server (`CI=true`) the variable is ignored and a test fails, so CI only compares.
