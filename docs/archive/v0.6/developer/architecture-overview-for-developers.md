> **Archived: describes the deleted v0.6 code.** This document is the v0.6 design record. The v2 rewrite deleted
> the code it describes ([#89](https://github.com/artemsemdev/CareBridge/issues/89)), which remains
> at the tag [`v0.6-legacy`](https://github.com/artemsemdev/CareBridge/releases/tag/v0.6-legacy). This copy is kept for history and is not maintained. The current architecture is in [docs/architecture](../../../architecture/README.md); see the [archive index](../README.md).

# Architecture Overview for Developers

**Document type:** Developer reference
**Last updated:** 2026-03-27

This is a practical guide for developers working in the CareBridge codebase. For the full architecture design, see [Solution Architecture](../architecture/solution-architecture.md).

---

> **Historical (v0.6).** This page describes the v0.6 stack, whose `src/gateway` played the BFF role and whose services
> lived in `src/services`. All of that code was deleted context by context at the strangler-fig cutovers, the last of it
> at [#89](https://github.com/artemsemdev/CareBridge/issues/89); the tag
> [`v0.6-legacy`](https://github.com/artemsemdev/CareBridge/releases/tag/v0.6-legacy) keeps it. For the code as it is
> now, read [Solution Structure](../../../developer/solution-structure.md) (the six bounded contexts in `src/Contexts`, their dependency
> rules and the architecture tests), the [BFF README](../../../../src/Bff/CareBridge.Bff/README.md) (the browser holds a
> session cookie, never a JWT; the BFF exchanges the session's token for one per context and every context validates
> it; no user headers and no mock authentication) and [Local Development](../../../developer/local-development.md).

## How the System Fits Together

```mermaid
graph TB
    UI[React Dashboard<br/>src/web/] -->|HTTP| BFF[BFF<br/>src/gateway/]

    BFF -->|HTTP| RPT[Reporting Service]
    BFF -->|HTTP| AUD[Audit Service]

    SB{{Service Bus / RabbitMQ}} -.->|consume events| AUD
    SB -.->|consume events| RPT

    AUD & RPT --> COSMOS[(Cosmos DB)]
```

**Two communication patterns:**
- **Solid arrows (→):** Synchronous HTTP. Used when a user is waiting for a response.
- **Dashed arrows (-.->):** Asynchronous events via Service Bus. Used when an action triggers downstream processing.

---

## Request Flow: Synchronous

When a user loads a page or submits a form:

1. React app sends HTTP request to BFF.
2. BFF validates JWT, extracts user context (userId, roles).
3. BFF forwards request to the appropriate backend service, passing user context via internal headers.
4. Backend service processes the request, reads/writes to its own database.
5. Response flows back through BFF to the React app.

**Key detail:** The BFF is the only service exposed to the internet. All backend services are internal (ClusterIP in Kubernetes, localhost in local dev).

---

## Request Flow: Asynchronous

When a service action triggers downstream processing:

1. Service commits its database transaction.
2. Within the same transaction (outbox pattern), an event record is written to an outbox table.
3. A background worker reads the outbox and publishes events to Service Bus (or RabbitMQ locally).
4. Downstream services consume the event from their subscription.
5. Each consumer processes the event and commits to its own database.
6. Consumer acknowledges the message to Service Bus.

**Why the outbox pattern:** Without it, you could commit to the database but fail to publish the event (or vice versa). The outbox ensures both happen or neither happens.

---

## Service Template Structure

Every service follows the same project layout:

```
src/services/{service-name}/
├── Program.cs                  # Host configuration, DI registration, middleware pipeline
├── Endpoints/                  # Minimal API endpoint definitions
│   ├── CaseEndpoints.cs
│   └── HealthEndpoints.cs
├── Domain/                     # Domain entities, value objects, enums
│   ├── Case.cs
│   └── CaseStatus.cs
├── Application/                # Command/query handlers, business logic
│   ├── Commands/
│   │   └── CreateCaseCommand.cs
│   ├── Queries/
│   │   └── GetCaseQuery.cs
│   └── EventHandlers/
│       └── OnCaseCreated.cs
├── Infrastructure/             # External integrations (DB, messaging, external APIs)
│   ├── Persistence/
│   │   ├── CaseDbContext.cs
│   │   ├── Migrations/
│   │   └── Repositories/
│   ├── Messaging/
│   │   ├── CaseEventPublisher.cs
│   │   └── ServiceBusConsumer.cs
│   └── ExternalServices/
├── Contracts/                  # Public DTOs, event definitions (shared with consumers)
│   ├── CaseCreatedEvent.cs
│   └── CaseDto.cs
├── appsettings.json
├── appsettings.Development.json
└── Dockerfile
```

---

## Key Patterns Used

### Minimal APIs (Not Controllers)
Endpoints are defined as static methods mapped in `Program.cs`:

```csharp
app.MapPost("/api/v1/cases", CreateCaseEndpoint.Handle)
   .RequireAuthorization("CareCoordinator");
```

### Command/Query Separation
Within each service, commands (writes) and queries (reads) are separated. MediatR or a similar dispatcher routes them:

```csharp
// Command
public record CreateCaseCommand(string PatientId, DateOnly DischargeDate, ...);
// Handler
public class CreateCaseHandler : IRequestHandler<CreateCaseCommand, CaseDto> { ... }
```

### Repository Pattern Over EF Core
Repositories encapsulate data access. Services don't call `DbContext` directly from endpoints or handlers:

```csharp
public interface ICaseRepository
{
    Task<Case?> GetByIdAsync(Guid caseId);
    Task<Case> CreateAsync(Case newCase);
}
```

### Outbox Pattern for Reliable Event Publishing
After a database commit, events are published via an outbox table:

1. Handler creates a domain entity and an outbox record in one transaction.
2. Background worker (`OutboxProcessor`) reads unsent outbox records.
3. Publishes each event to Service Bus/RabbitMQ.
4. Marks the outbox record as sent.

### Adapter Pattern for Cloud Services
Each cloud dependency has an interface with two implementations:

```csharp
public interface IEventPublisher
{
    Task PublishAsync<T>(T @event) where T : IDomainEvent;
}

// Azure implementation
public class ServiceBusEventPublisher : IEventPublisher { ... }

// Local development implementation
public class RabbitMqEventPublisher : IEventPublisher { ... }
```

The correct implementation is registered in DI based on the environment.

---

## How Auth Works

```
Entra ID → JWT → BFF validates → extracts claims → passes to backend
```

1. User logs in via Microsoft Entra ID (OIDC flow in the React app).
2. React app sends the JWT as a `Bearer` token in the `Authorization` header.
3. BFF validates the JWT (signature, expiry, audience).
4. BFF extracts user claims: `userId`, `roles`, `email`.
5. BFF passes these as trusted internal headers to backend services: `X-User-Id`, `X-User-Roles`.
6. Backend services use these headers for authorization decisions.

**In local development (v0.6):** A mock auth middleware generated fake claims for a configurable role. The AppHost now switches it off (`Auth__UseMockAuth=false`), because the v2 BFF in front of the gateway signs users in with Keycloak (#49).

---

## How to Add a New Endpoint

1. **Define the endpoint** in `Endpoints/`:
   ```csharp
   public static class GetCaseByIdEndpoint
   {
       public static async Task<IResult> Handle(Guid caseId, ICaseRepository repo)
       {
           var c = await repo.GetByIdAsync(caseId);
           return c is null ? Results.NotFound() : Results.Ok(c.ToDto());
       }
   }
   ```

2. **Register in Program.cs:**
   ```csharp
   app.MapGet("/api/v1/cases/{caseId}", GetCaseByIdEndpoint.Handle)
      .RequireAuthorization();
   ```

3. **Add a unit test** in `tests/unit/{service}/`.

---

## How to Add a New Event

1. **Define the event contract** in `Contracts/`:
   ```csharp
   public record CaseEscalatedEvent(Guid CaseId, string Reason, DateTime EscalatedAt);
   ```

2. **Publish from the handler:**
   ```csharp
   await _eventPublisher.PublishAsync(new CaseEscalatedEvent(case.Id, reason, DateTime.UtcNow));
   ```

3. **Add a consumer in the subscribing service** under `Application/EventHandlers/`.

4. **Register the subscription** in Service Bus topic configuration (or RabbitMQ binding for local dev).

5. **Add contract tests** validating the event schema matches what consumers expect.

---

## Where to Find Things

| Concept | Location |
|---|---|
| API routes | `src/services/*/Endpoints/` and `src/gateway/Endpoints/` |
| Database schema | `src/services/*/Infrastructure/Persistence/Migrations/` |
| Event definitions | `src/services/*/Contracts/` and `src/shared/Events/` |
| Shared middleware | `src/shared/` (correlation ID, health checks, OTEL config) |
| Azure infrastructure (Bicep generated by the AppHost) | `infra/azure/`, see [Azure landing zone](../../../deployment/azure.md) |
| Azure deploy and teardown scripts | `scripts/azure/` |
| CI/CD workflows | `.github/workflows/` |
| Synthetic data | `tools/synthetic-data-generator/` |
| Architecture docs | `docs/architecture/` |
| ADRs | `docs/decisions/` |
