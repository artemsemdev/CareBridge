# CareBridge.BuildingBlocks.Security

Zero-trust service authentication and permission-based authorization for v2 contexts
([#50](https://github.com/artemsemdev/CareBridge/issues/50), [ADR-018](../../../docs/decisions/018-identity-oidc-bff.md)).
The full guide is [docs/developer/security.md](../../../docs/developer/security.md).

| Area | Public API | Folder |
|---|---|---|
| Host wiring | `AddCareBridgeSecurity()`, `UseCareBridgeSecurity()`, `CareBridgeSecurityOptions` (`CareBridge:Security`: `Authority`, `Issuer`, `Audience`, `AuthorizedParty`, `MachineClients`, `AllowHttpMetadata`, `ClockSkew`) | root, `Authentication/` |
| Permissions and roles | `Permissions` (one constant per ADR-018 §4 row, `All`, `IsKnown`), `Roles`, `RolePermissions` (`ByRole`, `Grants`, `RolesWith`, `For(roles)`, `For(principal)`), `ApplicationRoles` and `ApplicationRolePermissions` (machine clients, #73), `CareBridgeClaimTypes` | root |
| Authorization | `RequirePermission(permission)` on an endpoint or group, `RequiredPermissionMetadata`, `PermissionPolicies` (`Fallback`, `For`, `RolesGranting`, `Configure`) | `Authorization/` |
| Actor | `ICurrentActor` (`Actor`, `GetRequiredActor()`), `Actor` (`Subject`, `DisplayName`, `Roles`, `Permissions`, `HasPermission`, `FromPrincipal`), `SubjectUserIds.FromSubject` (the `<role>UserId` of an integration event: a GUID subject as it is, any other subject as an RFC 9562 v8 name-based UUID) | `Actors/` |

What `AddCareBridgeSecurity` does:

- Validates every request's bearer token with the JwtBearer handler: RS256 only, the signing keys and (unless `Issuer`
  is set, which then is the only accepted `iss`) the issuer from the configured authority's discovery document, the
  context's own audience, lifetime with a 30 second clock skew, and exactly one `azp` claim equal to `AuthorizedParty`
  (the BFF client: `carebridge-bff` in Keycloak, the BFF app's client ID in Entra External ID). Claims are not
  remapped: `sub`, `name` and `roles` stay as the identity provider signed them. Keycloak (realm roles) and Entra
  External ID (app roles, #203) both put the user's roles in `roles`, so one matrix serves both.
- Fails at startup when `Authority`, `Audience` or `AuthorizedParty` is missing, or the authority or a configured
  issuer is not an absolute HTTP(S) URL. Discovery over plain HTTP is allowed only in the Development environment, or when
  `AllowHttpMetadata` is set explicitly (the AppHost sets it for the local Keycloak container).
- Accepts, besides the BFF's, the tokens of the machine clients listed in `MachineClients` (#73), whose `azp` is their
  own client ID. Such a token must carry application roles only (`ApplicationRoles`, for example `Observations.Ingest`),
  and a BFF token must carry none; anything else is a `401`. Without `MachineClients` only the BFF is trusted.
- Registers one policy per permission, satisfied by the roles that grant it in `RolePermissions` and
  `ApplicationRolePermissions` (`PermissionPolicies.RolesGranting`). The fallback and
  default policies require an authenticated user, so an endpoint without metadata is never anonymous. Only the
  ServiceDefaults health probes (`/health/live`, `/health/ready`) opt out with `AllowAnonymous()`.
- Registers `ICurrentActor`, which reads the actor from the validated token only, never from a header or the body.

Client credentials (machine-to-machine) tokens: two machine clients exist. The device simulator records readings through
monitoring (`ApplicationRoles.ObservationsIngest`). The synthetic data generator populates the demo through care
management, monitoring and coordination (`ApplicationRoles.SyntheticDataGenerate`, #99). See
[security.md](../../../docs/developer/security.md#6-client-credentials).

Dependencies: the ASP.NET Core shared framework and `Microsoft.AspNetCore.Authentication.JwtBearer`. Like every
building block it never references a context (`tests/Architecture.Tests`), and a context's `*.Domain` project may not
use it. Every context `*.Api` project must reference it (`SolutionLayoutTests`).

Tests: `tests/BuildingBlocks.Security.Tests` (the matrix against the ADR table, startup validation, a secured service
over HTTP with real tokens, Entra External ID-shaped tokens, the authorization-matrix kit) and `tests/Identity.Integration.Tests` (`ServiceTrustTests`:
tokens issued by the real Keycloak realm). The test tokens and the matrix kit live in
`CareBridge.BuildingBlocks.Testing/Auth`.
