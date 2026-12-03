# SampleContext

The SampleContext bounded context, scaffolded from the `carebridge-context` template
([templates/carebridge-context](../../../templates/carebridge-context/README.md)).

| Project | What it holds |
|---------|---------------|
| `SampleContext.Domain` | The domain model: aggregates, state machines and rules. No infrastructure. |
| `SampleContext.Contracts` | The integration events other contexts consume. The only project they may reference. |
| `SampleContext.Api` | The host: vertical-slice features, `SampleContextDbContext` and its migrations, messaging and telemetry. |
| `SampleContext.Migrator` | Applies the migrations, creates Wolverine's message store and seeds. Runs before the API. |

## Wire it into the AppHost

Add the context to `src/AppHost/CareBridge.AppHost/AppHost.cs`. Replace the Service Bus lines there with
`AddCareBridgeServiceBus` once, then add one block per context:

```csharp
// Once, instead of builder.AddAzureServiceBus("messaging").RunAsEmulator(...).
var serviceBus = builder.AddCareBridgeServiceBus(options.UseAzureSqlEdge);

// One topic per event version, with a subscription per consuming context. Audit subscribes to every event
// (docs/architecture/event-contract-policy.md, section 7); add the other consumers as they are built. The emulator
// does not start with a topic that has no subscription.
serviceBus.AddCareBridgeIntegrationEvent<SampleContext.Contracts.ExampleItemOpened>("audit");

// Database sample-context-db, migrator sample-context-migrator, then the API once the migrator has succeeded.
// WithCareBridgeIdentity: the API accepts only tokens issued to the BFF for its own audience: carebridge-sample-context
// in the local realm, the API app's client ID (parameter sample-context-api-client-id) in Entra External ID.
// identity is the AppHost's identity provider (Keycloak in run mode, Entra External ID when published), already there.
builder.AddCareBridgeContext(
        "sample-context",
        apiProjectPath: "../../Contexts/SampleContext/SampleContext.Api/SampleContext.Api.csproj",
        migratorProjectPath: "../../Contexts/SampleContext/SampleContext.Migrator/SampleContext.Migrator.csproj")
    .WithCareBridgeMessaging(serviceBus)
    .WithCareBridgeIdentity(identity);
```

The audience `carebridge-sample-context` must be a client in `infra/keycloak/carebridge-realm.json` and listed in
`CareBridgeIdentityHostingExtensions.Audiences`; the six ADR-018 contexts already are. Without the settings
`WithCareBridgeIdentity` passes, the API does not start (docs/developer/security.md).

The AppHost needs the Contracts project for the event types, as a library rather than a resource. Add it to
`CareBridge.AppHost.csproj`:

```xml
<ProjectReference Include="..\..\Contexts\SampleContext\SampleContext.Contracts\SampleContext.Contracts.csproj" IsAspireProjectResource="false" />
```

The context name, `sample-context`, must match `InfrastructureHostingExtensions.ContextName` in the API. The
database connection name, `sample-context-db`, must match `SampleContextDbContext.ConnectionName`.

## Add an endpoint

Every endpoint declares one permission next to its route in `Features/FeatureRegistration.cs`
(`.RequirePermission(Permissions.<Area>.<Action>)`, ADR-018 §4) and has a row in the matrix of
`tests/SampleContext.Api.Tests/Security/AuthorizationMatrixTests.cs`. The completeness test there fails until both
are in place.

## Change the model

Add a migration from the repository root after changing the model:

```bash
dotnet ef migrations add <Name> \
  --project src/Contexts/SampleContext/SampleContext.Api \
  --output-dir Infrastructure/Persistence/Migrations
```

`HostWiringTests.Migrations_MatchTheModel` fails until you do.

## Change a contract

Export the JSON schema and the snapshot of a new or changed event, then commit both:

```bash
CAREBRIDGE_EXPORT_EVENT_SCHEMAS=true dotnet test tests/Contracts.Tests
```

See [docs/architecture/event-contract-policy.md](../../../docs/architecture/event-contract-policy.md).
