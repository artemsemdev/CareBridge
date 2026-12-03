# CareBridge.BuildingBlocks.Security

Zero-trust service authentication and permission-based authorization for v2 contexts
([#50](https://github.com/artemsemdev/CareBridge/issues/50), [ADR-018](../../../docs/decisions/018-identity-oidc-bff.md)).
The full guide is [docs/developer/security.md](../../../docs/developer/security.md).

| Area | Public API | Folder |
|---|---|---|
| Host wiring | `AddCareBridgeSecurity()`, `UseCareBridgeSecurity()`, `CareBridgeSecurityOptions` (`CareBridge:Security`: `Authority`, `Issuer`, `Audience`, `AuthorizedParty`, `AllowHttpMetadata`, `ClockSkew`) | root, `Authentication/` |
| Permissions and roles | `Permissions` (one constant per ADR-018 §4 row, `All`, `IsKnown`), `Roles`, `RolePermissions` (`ByRole`, `Grants`, `RolesWith`, `For(roles)`, `For(principal)`), `CareBridgeClaimTypes` | root |
| Authorization | `RequirePermission(permission)` on an endpoint or group, `RequiredPermissionMetadata`, `PermissionPolicies` (`Fallback`, `For`, `Configure`) | `Authorization/` |
| Actor | `ICurrentActor` (`Actor`, `GetRequiredActor()`), `Actor` (`Subject`, `DisplayName`, `Roles`, `Permissions`, `HasPermission`, `FromPrincipal`) | `Actors/` |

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
- Registers one policy per permission, satisfied by the roles that grant it in `RolePermissions`. The fallback and
  default policies require an authenticated user, so an endpoint without metadata is never anonymous. Only the
  ServiceDefaults health probes (`/health/live`, `/health/ready`) opt out with `AllowAnonymous()`.
- Registers `ICurrentActor`, which reads the actor from the validated token only, never from a header or the body.

Client credentials (machine-to-machine) tokens are not issued today; see
[security.md](../../../docs/developer/security.md#client-credentials).

Dependencies: the ASP.NET Core shared framework and `Microsoft.AspNetCore.Authentication.JwtBearer`. Like every
building block it never references a context (`tests/Architecture.Tests`), and a context's `*.Domain` project may not
use it. Every context `*.Api` project must reference it (`SolutionLayoutTests`).

Tests: `tests/BuildingBlocks.Security.Tests` (the matrix against the ADR table, startup validation, a secured service
over HTTP with real tokens, Entra External ID-shaped tokens, the authorization-matrix kit) and `tests/Identity.Integration.Tests` (`ServiceTrustTests`:
tokens issued by the real Keycloak realm). The test tokens and the matrix kit live in
`CareBridge.BuildingBlocks.Testing/Auth`.
