# contracts/events

The published JSON Schemas of the v2 integration events: one file per event type and version, named
`<type>.v<version>.schema.json`, for example `carebridge.care-management.case-opened.v1.schema.json`.

Each schema describes the event payload (the CloudEvents `data`) as it travels on the bus, in the wire format of
`IntegrationEventJson.Options` (camelCase, enums as names). It is exported from the event's C# record with the
built-in `System.Text.Json` `JsonSchemaExporter`. Do not edit these files by hand.

The folder is empty until the first context publishes events (M3). Concrete events are added and exported when each
context is scaffolded; the planned catalog is in
[docs/architecture/event-contract-policy.md](../../docs/architecture/event-contract-policy.md#7-planned-v2-event-catalog).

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
