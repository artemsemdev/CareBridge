# Security: Service Authentication and Authorization

**Document type:** Developer guide
**Last updated:** 2026-12-03

This guide covers how a v2 bounded context authenticates every request and authorizes it by permission. It implements
[#50](https://github.com/artemsemdev/CareBridge/issues/50) and follows
[ADR-018](../decisions/018-identity-oidc-bff.md) §3 (zero trust), §4 (the persona → role → permission matrix) and §5
(how it is tested). The tokens come from the Keycloak realm in
[infra/keycloak/carebridge-realm.json](../../infra/keycloak/carebridge-realm.json) (#48). The BFF obtains them
(#49, [its README](../../src/Bff/CareBridge.Bff/README.md)).

---

## 1. The pieces

| Piece | Where | What it does |
|---|---|---|
| `CareBridge.BuildingBlocks.Security` | `src/BuildingBlocks/CareBridge.BuildingBlocks.Security/` | `AddCareBridgeSecurity()`, `UseCareBridgeSecurity()`, `Permissions`, `Roles`, `RolePermissions`, `RequirePermission()`, `ICurrentActor` ([README](../../src/BuildingBlocks/CareBridge.BuildingBlocks.Security/README.md)) |
| Test tokens and the matrix kit | `src/BuildingBlocks/CareBridge.BuildingBlocks.Testing/Auth/` | `TestTokenIssuer`, `Personas`, `UseCareBridgeTestTokens()`, `EndpointAuthorizationMatrix`, `EndpointAuthorizationAudit`, `AuthorizationMatrixClient`, `AuthorizationProbe`, `InvalidTokenKind` |
| AppHost wiring | `src/AppHost/CareBridge.Hosting/CareBridgeIdentityHostingExtensions.cs`, `CareBridgeEntraExternalIdHostingExtensions.cs` | `AddCareBridgeKeycloak()` (#48), `AddCareBridgeEntraExternalId()` (#203), `ICareBridgeIdentityProvider`, `WithCareBridgeIdentity()`, `AudienceFor(context)` |
| Template | `templates/carebridge-context/` | Every generated context is secured, with its matrix and completeness tests |
| Tests | `tests/BuildingBlocks.Security.Tests/`, `tests/Identity.Integration.Tests/` | The matrix against the ADR table, startup validation, a secured service over HTTP, the kit itself, and real Keycloak tokens (`ServiceTrustTests`) |

## 2. Securing a context

The template does this already. A context's `Program.cs` adds security after the API building block and uses it before
the endpoints:

```csharp
builder.AddCareBridgeApi();
builder.AddCareBridgeSecurity();
...
app.UseCareBridgeApi();
app.UseCareBridgeSecurity();
app.UseCareBridgeIdempotency();
```

`AddCareBridgeSecurity` reads the `CareBridge:Security` section:

| Setting | Meaning | Set by |
|---|---|---|
| `Authority` | The OIDC authority, for example `http://localhost:8080/realms/carebridge`. Its discovery document gives the signing keys and, unless `Issuer` is set, the issuer. | `WithCareBridgeIdentity` |
| `Issuer` | Optional: the only accepted `iss`, when it differs from the authority. Entra External ID's discovery document lives under the tenant's subdomain, but its tokens name `https://<tenant ID>.ciamlogin.com/<tenant ID>/v2.0`. | `WithCareBridgeIdentity` in publish mode only |
| `Audience` | The context's own audience: `carebridge-<context>` locally, the API app registration's client ID in Entra. A token for another context is refused. | `WithCareBridgeIdentity` |
| `AuthorizedParty` | The client the token must have been issued to (`azp`): the BFF, `carebridge-bff` locally, the BFF app registration's client ID in Entra. | `WithCareBridgeIdentity` |
| `AllowHttpMetadata` | Allows discovery over plain HTTP outside Development. Only for the local Keycloak container. | `WithCareBridgeIdentity` (`true` locally, `false` in Azure) |
| `ClockSkew` | Lifetime tolerance, 30 seconds by default, at most 5 minutes. | Optional |

The service **fails to start** when `Authority`, `Audience` or `AuthorizedParty` is missing, when the authority or a
configured issuer is not an absolute HTTP(S) URL, or when either uses HTTP outside Development without
`AllowHttpMetadata`. There is no fallback and
no development bypass. The values are not secrets; nothing in `CareBridge:Security` is a credential.

Token validation (ADR-018 §3):

- RS256 only. HS256, `none` and other RSA variants are refused.
- The signature is checked against the keys from the authority's JWKS, and `iss` must equal the discovery document's
  issuer, or exactly `Issuer` when that is set (then no other issuer is accepted).
- `aud` must contain the configured audience.
- `exp` and `nbf` are checked with the clock skew.
- There must be exactly one `azp` claim, equal to `AuthorizedParty`.
- Claims are not remapped (`MapInboundClaims = false`): the name claim is `name` and the role claim is `roles`, exactly
  as Keycloak and Entra issue them.

### AppHost

The AppHost passes the settings to a context with one call. `identity` is the identity provider of the mode: Keycloak
in run mode, Microsoft Entra External ID when published (#203); both implement `ICareBridgeIdentityProvider`.

```csharp
ICareBridgeIdentityProvider identity = builder.ExecutionContext.IsRunMode
    ? builder.AddCareBridgeKeycloak("../../../infra/keycloak/carebridge-realm.json", options.BffUrl)
    : builder.AddCareBridgeEntraExternalId();   // AppHost.cs also points the BFF at the same provider

builder.AddCareBridgeContext("care-management", apiProjectPath, migratorProjectPath, postgres)
    .WithCareBridgeIdentity(identity);   // carebridge-care-management; in Azure, parameter care-management-api-client-id
```

In run mode `WithCareBridgeIdentity` sets `CareBridge__Security__Authority`, `__Audience`, `__AuthorizedParty` and
`__AllowHttpMetadata`, and makes the context wait for Keycloak. When published it sets the tenant's authority, the
`__Issuer`, the API's client ID from a new parameter `<context>-api-client-id`, the BFF's client ID and
`__AllowHttpMetadata=false`, all non-secret deployment parameters that `infra/entra/setup-entra.ps1` prints
([Identity and Access](../architecture/identity.md#what-the-context-apis-validate)). A new context therefore also needs
its `CAREBRIDGE_<CONTEXT>_API_CLIENT_ID` in `scripts/azure/deploy.sh` and `.github/workflows/deploy.yml`. The audience defaults to `AudienceFor(name)`, which is
`carebridge-<name>`. It must be one of the audiences the realm defines (`CareBridgeIdentityHostingExtensions.Audiences`),
otherwise the AppHost throws. A new context therefore also adds its audience client to
`infra/keycloak/carebridge-realm.json` and to `Audiences` (#48).

## 3. Declaring a permission on an endpoint

Every endpoint declares exactly one permission, next to its route:

```csharp
group.MapEndpoint<OpenCaseEndpoint>().RequirePermission(Permissions.Cases.Write);
group.MapEndpoint<GetCaseEndpoint>().RequirePermission(Permissions.Cases.Read);
```

- `Permissions` has one constant per row of the ADR-018 §4 table. An unknown string throws at startup.
- `RolePermissions` is that table in code. `BuildingBlocks.Security.Tests` parses the ADR's markdown table and fails if
  the two differ, so a change to the matrix is a change to the ADR first.
- Each permission is an authorization policy of the same name. It is satisfied when the token's `roles` contain a role
  that grants the permission. Permissions exist only in code; the identity provider issues roles.
- The fallback policy and the default policy require an authenticated user. An endpoint without metadata is never
  anonymous; it fails the completeness test (section 5) instead.
- `AllowAnonymous()` is allowed only on the health probes, `/health/live` and `/health/ready`, which ServiceDefaults
  maps. These are the paths ADR-018 calls `/healthz`, `/ready` and `/startup`.
- A resource-based check (for example "only the assignee completes a task") may narrow access inside the handler. It
  never widens it.

Why policies and not a claims transformation that adds permission claims: the principal stays exactly what the identity
provider signed, the policies can be listed and inspected by the completeness test, and no code creates or modifies a
principal (the no-mock-auth rule, section 7).

## 4. The actor

`ICurrentActor` gives the actor of the current request, taken from the validated token only:

```csharp
public sealed class CloseCaseHandler(ICurrentActor currentActor, ...)
{
    public async Task HandleAsync(...)
    {
        var actor = currentActor.GetRequiredActor(); // Subject (sub), DisplayName (name), Roles, Permissions
        ...
    }
}
```

Request bodies and headers never carry an actor. The template's `CurrentActorAuditAccessor` feeds the subject to the
Data building block's audit columns (`CreatedBy`, `UpdatedBy`).

An integration event names a user as a `<role>UserId` GUID, never as the subject string, which is free text to the PHI
guard. `SubjectUserIds.FromSubject(actor.Subject)` gives that id: the subject itself when it is a GUID (Keycloak, Entra),
otherwise an RFC 9562 version 8 name-based UUID of it (the test personas' `synthetic-persona-cora`). Every context uses
this one function, so a user has the same id in every event; coordination's `task-completed` and `task-assigned` (#77)
were the first.

## 5. The authorization-matrix tests

Each context has `tests/<Context>.Api.Tests/Security/AuthorizationMatrixTests.cs`. Its `Matrix` lists every endpoint and
its permission:

```csharp
public static EndpointAuthorizationMatrix Matrix { get; } = new()
{
    { "POST", "/api/v1/cases", Permissions.Cases.Write },
    { "GET", "/api/v1/cases/{id:guid}", Permissions.Cases.Read },
};
```

The class runs against the real API in a `WebApplicationFactory` with the real JwtBearer handler and needs no Docker:

| Test | What it checks |
|---|---|
| Completeness | `EndpointAuthorizationAudit` enumerates `EndpointDataSource` and fails, listing every problem, when an endpoint is missing from the matrix (with the row to add), declares no permission or more than one, declares a different permission than the matrix, is anonymous outside the health probes, or carries other authorization data; when a matrix row has no endpoint; when the fallback policy does not deny anonymous callers; or when a permission policy's roles differ from `RolePermissions`. |
| Persona × endpoint | Every persona (Cora, Dr. Lee, Omar, Ava) against every endpoint. A persona whose role grants the permission must be let through; every other persona must get `403`. |
| Anonymous | Every endpoint without a token returns `401` with a `Bearer` challenge. |
| Invalid tokens | Another context's audience, a wrong issuer, an expired token, a token not valid yet, a missing or wrong `azp`, RS512, HS256, no signature and an unknown signing key each return `401`. |

Adding an endpoint is three lines: the endpoint, its `RequirePermission`, and its matrix row. The completeness test
fails until all three agree.

### How the tokens work

`TestTokenIssuer` holds an RSA key that exists only in the test process. `UseCareBridgeTestTokens(issuer, audience)` sets
the security settings and gives JwtBearer a static OpenID configuration with that issuer and key. Everything else is the
production configuration: the same validation parameters, the same `azp` check, the same policies. No code path creates
a principal; each request carries a signed JWT.

```csharp
builder.UseCareBridgeTestTokens(Tokens, Audience);
...
var client = factory.CreateClient();
client.DefaultRequestHeaders.Authorization = new("Bearer", Tokens.CreateToken(Personas.Cora, Audience));
```

### The authorization probe

The persona test must not depend on the endpoint's behavior or a database. `UseCareBridgeTestTokens` registers
`AuthorizationProbe`, which wraps the authorization result handler. When a request carries the header
`X-CareBridge-Authorization-Probe` and authorization **succeeds**, it answers `204` with
`X-CareBridge-Authorization-Probe-Result: authorized` instead of running the endpoint. A `401` or `403` is the real
challenge or forbid. A request without the header runs normally, so the other API tests are unaffected. The probe exists
only in the Testing building block.

The authorization factory uses the Production environment, placeholder connection strings and no Wolverine
persistence or transports, so it starts without Docker.

## 6. Client credentials

All user calls are BFF → service with a user token, and messages run under each service's own identity. Two non-user
callers exist. The first is the one ADR-018 §3 expected: the synthetic remote-monitoring feed, the device simulator
(`tools/DeviceSimulator`, #73). The monitoring milestone decided for the client credentials grant over publishing
through Service Bus: the simulator then exercises the same batch API, validation and idempotency as any device would.
The second is the synthetic data generator and demo reset (`tools/SyntheticData`, #99). It populates the demo through
the care-management, monitoring and coordination APIs the same way, so every event, alert, task and audit record is the
real one.

- **Identity.** Keycloak client `carebridge-device-simulator`: confidential, client credentials only, `fullScopeAllowed`
  off, its service account holding the client role `Observations.Ingest` of `carebridge-monitoring`, emitted in `roles`.
  Its tokens have `aud` `carebridge-monitoring`, `azp` `carebridge-device-simulator`, no `name`. The secret is the
  generated parameter `keycloak-device-simulator-secret`.
- **Identity of the generator.** Keycloak client `carebridge-synthetic-data`, the same shape. Its service account
  (`sub` `synthetic-data-generator`) holds the client role `SyntheticData.Generate` of `carebridge-care-management`,
  `carebridge-monitoring` and `carebridge-coordination`. The three audiences are optional client scopes, so each token it
  requests (`scope=<audience>`) has one audience. The secret is the generated parameter `keycloak-synthetic-data-secret`.
- **Application roles.** `ApplicationRoles` lists the roles a machine client may hold, and `ApplicationRolePermissions`
  maps them to permissions, next to `RolePermissions`. `Observations.Ingest` grants `observations.record` and nothing
  else. `SyntheticData.Generate` grants what a coordinator and a clinician do to populate a case:
  - `cases.read` and `cases.write`;
  - `careplans.read` and `careplans.write`;
  - `observations.record`;
  - `alerts.read` and `alerts.triage`;
  - `coordination.read`, `coordination.write` and `coordination.assign`.

  It grants no audit, insights or notification permission. No new permission was needed. The persona matrix and the
  realm roles stay the four personas (ADR-018 §4).
- **Trust.** `CareBridge:Security:MachineClients` lists the client IDs a context accepts besides `AuthorizedParty`. The
  AppHost sets it on monitoring for the simulator, and on care management, monitoring and coordination for the
  generator (`TrustMachineClient`, which also checks that the client's audiences include the context's). Each client keeps
  its own index in the list, so monitoring trusts both.
  A machine client's token must carry application roles only, and a BFF token none, so a persona role can never reach a
  context through a machine identity and an application role never through the BFF. A machine token without a role is
  authenticated but authorized for nothing (`403`).
- **Tests.** `MachineClients` in the Testing building block is the Object Mother; `TestTokenIssuer.CreateToken(machineClient)`
  mints its tokens; `UseCareBridgeTestTokens(..., machineClients)` trusts it; `Matrix.MachineClientCases(...)` and
  `AssertMachineClientAsync` add a row per endpoint to a context's matrix. `tests/Identity.Integration.Tests` checks the
  real realm's token and trust.
- **Azure.** The simulator is not wired: it is a local demo tool and is not in the publish model. M2M tokens are a
  billed add-on in Entra External ID; [infra/entra/README.md](../../infra/entra/README.md#device-simulator-not-created)
  describes the app role and app registration someone would create. The generator is published, as the manually
  triggered job `demo-reset`. Its app registration is created by hand
  ([infra/entra/README.md](../../infra/entra/README.md#synthetic-data-generator)). Its client ID is the parameter
  `synthetic-data-client-id`, which the three APIs trust, and its secret is the Key Vault secret
  `synthetic-data-client-secret`.

## 7. Architecture rules

`tests/Architecture.Tests` enforces:

- Security is an infrastructure building block: a context's `*.Domain` project may not use it.
- Every context `*.Api` project references `CareBridge.BuildingBlocks.Security` (`SolutionLayoutTests`).
- No v2 code outside the Testing building block creates a principal or an authentication handler: `ClaimsIdentity`,
  `GenericIdentity`, `GenericPrincipal`, `AuthenticationTicket` and `AuthenticationHandler<T>` are off limits (ADR-018
  §3, "no mock authentication anywhere").

## 8. Scope and known gaps

- **Building-block sample hosts are not secured.** `tests/BuildingBlocks.Api.SampleApi`, `tests/Data.Sample` and
  `tests/Messaging.Sample` are test fixtures of the Api, Data and Messaging blocks, not v2 endpoints, and they test
  those blocks in isolation.
- **OpenAPI and Scalar in Development** sit behind the fallback policy, so they need a token. The OpenAPI document does
  not yet declare a bearer security scheme.
- **The BFF (#49)** reuses `RolePermissions.For(principal)` for the `/bff/user` permissions and runs
  `EndpointAuthorizationAudit` with its own anonymous allow-list (health probes, the SPA's files, `/bff/login`,
  `/bff/logout` and the end-session redirect; the OIDC callbacks are handled by middleware, not endpoints). It checks
  no permission itself and has no matrix: its endpoints need a session, and the contexts behind it enforce the
  permissions. Its tests sign in against a fake OIDC provider (`tests/Bff.Tests`) and against the real Keycloak realm
  (`tests/Bff.Integration.Tests`), because the BFF is the OIDC client rather than a token-validating API.
