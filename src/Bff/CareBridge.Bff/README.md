# CareBridge.Bff

The v2 Backend-for-Frontend ([#49](https://github.com/artemsemdev/CareBridge/issues/49),
[ADR-018 §1](../../../docs/decisions/018-identity-oidc-bff.md)). The browser talks to the BFF only, on one origin:

- it signs users in with OpenID Connect and keeps the session on the server, so the browser holds a cookie and never
  a token;
- it routes `/api/{context}/...` to the v2 context APIs with YARP, each request carrying an access token for that
  context's audience, and the FHIR R4 facade's paths under `/fhir/r4` to the context that serves each (see
  [FHIR routes](#fhir-routes));
- it serves the v2 SPA (`src/Frontend`): the Vite dev server behind it in Aspire, the `pnpm build` output from
  `wwwroot` when published;
- it pushes live updates to the SPA over SignalR (#81, [ADR-020](../../../docs/decisions/020-live-updates-signalr-in-the-bff.md)),
  fed by its own Service Bus subscription `bff` (see [Live updates](#live-updates)).

`CareBridge.Bff.Migrator` (next to this project) applies the BFF's EF Core migrations to its own PostgreSQL database
(`bff`) and exits; the AppHost starts the BFF after it has finished. The BFF may reference only the building blocks and
ServiceDefaults, never a context (`tests/Architecture.Tests`).

## Endpoints

| Path | Who | What |
|---|---|---|
| `GET /bff/login?returnUrl=/path` | Anonymous, browser navigation | Starts the authorization code flow and returns to `returnUrl` (local URLs only; anything else returns to `/`). Already signed in: redirects straight to `returnUrl`. |
| `GET /signin-oidc` | The identity provider's redirect | The OIDC handler's callback: redeems the code, creates the session, redirects to `returnUrl`. |
| `GET /bff/user` | Session, `X-CSRF: 1` | `{ sub, name, roles, permissions }`. `permissions` come from `RolePermissions.For(user)` in `CareBridge.BuildingBlocks.Security`, the same matrix the services enforce; the SPA uses them only to show or hide actions. Never a token. `Cache-Control: no-store`. |
| `GET /bff/demo/status` | Anonymous, `X-CSRF: 1` | `{ lastResetAt, seed, synthetic }` for the demo banner (#100): the end of the last demo reset (`null` before the first), its seed (`Bff:Demo:Seed`, 99, before the first) and `synthetic: true`. No patient or user data. Read from `demo_runs`, which the synthetic data generator writes ([Demo data](../../../docs/developer/demo-data.md#reset-the-demo)), and cached for 15 seconds. `Cache-Control: no-store`. |
| `POST /bff/logout` | Anonymous (succeeds with an expired session too), `X-CSRF: 1` | Revokes the refresh token, deletes the session and the cookie, and returns `{ logoutUrl }`. |
| `GET /bff/logout/end-session?handle=...` | Anonymous, browser navigation | Redeems the single-use handle (valid 2 minutes) that `POST /bff/logout` returned and redirects to the identity provider's end-session endpoint with the `id_token_hint` (RP-initiated logout), which returns to `/signout-callback-oidc` and then `/`. The ID token never reaches the browser. |
| `GET /bff/demo/personas` | Anonymous, `X-CSRF: 1`; only with the demo sign-in on | `{ personas: ["ava", "cora", "dr-lee", "omar"] }`: the keys of the personas the one-click sign-in offers. Never a user name or a password. See [Demo sign-in](#demo-sign-in). |
| `POST /bff/demo/sign-in` | Anonymous, `X-CSRF: 1`; only with the demo sign-in on | `{ persona, returnUrl }` → `{ redirectUrl }`, the BFF's own `/signin-oidc?code=…&state=…` for the browser to navigate to. `400` for an unknown persona, `409` when already signed in, `502` when the identity provider did not sign the persona in. |
| `/bff/hubs/live` (SignalR: `POST .../negotiate`, then the WebSocket or long polling) | Session; `X-CSRF: 1` on negotiate and long polling, the BFF's own `Origin` on the WebSocket upgrade | Server-to-client pushes of PHI-free ids; see [Live updates](#live-updates). |
| `/api/{context}/{**rest}` | Session, `X-CSRF: 1` | Proxied to the context's `/api/{rest}` with `Authorization: Bearer <token for carebridge-{context}>`. |
| `/fhir/r4`, `/fhir/r4/metadata`, `/fhir/r4/Bundle`, `/fhir/r4/CarePlan/...`, `/fhir/r4/Task/...`, `/fhir/r4/Observation/...` | Session, `X-CSRF: 1` | The FHIR R4 facade ([ADR-022](../../../docs/decisions/022-fhir-r4-facade-with-the-firely-sdk.md)): proxied at the same path to the context that serves each path, with a token for its audience. See [FHIR routes](#fhir-routes). |
| `/health/live`, `/health/ready` | Anonymous | ServiceDefaults probes. |
| Anything else | Anonymous | The SPA: a file from `wwwroot`, `index.html` for a client-side route, or `404` for a missing file. In Aspire run mode, the Vite dev server. |

Any other path under `/api`, `/fhir` or `/bff` is a `404` ProblemDetails, never `index.html`. That includes the v0.6 API paths the
legacy gateway served (`/api/cases`, `/api/dashboard`, `/api/cases/{caseId}/timeline`, ...): the BFF's legacy routes
were removed with the legacy stack at the last cutover (#89).

## Session

- **Cookie** `__Host-carebridge-session`: `HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/`, no `Domain`, no expiry
  (a browser-session cookie). It holds only a random session key.
- **Ticket store.** The cookie handler's `ITicketStore` is `Sessions/DatabaseTicketStore`: the authentication ticket,
  with the ID, access and refresh tokens, is serialized, encrypted with ASP.NET Core Data Protection and stored in the
  `user_sessions` table under the SHA-256 of the session key. Reading the database gives neither a cookie nor a token.
  Renewing a session that was removed (logout) never brings it back. `ExpiredSessionCleaner` deletes expired rows every
  10 minutes.
- **Read on every API and BFF request, never for the SPA.** Each `/api` and `/bff` request reads its session from the
  database, so a logout or an expiry takes effect on the next request; there is no cache. The SPA's own requests read
  none: the built files are served before authentication, and so are the Vite dev servers' routes and the `index.html`
  fallback, which are sessionless endpoints (`Sessions/SessionlessEndpoints`): anonymous, no session read, no rate-limit
  permit. In Aspire run mode a page load is hundreds of module requests with the cookie: before, each read the session
  and took a connection. The OIDC callbacks, which the catch-alls also match, still go through authentication.
- **Connection pool.** At most 30 connections (`Maximum Pool Size`, `Persistence/BffConnectionPool`) unless the
  connection string sets its own: the BFF shares its PostgreSQL server with the contexts, and Npgsql's default of 100
  is a whole server's default `max_connections`.
- **Data Protection keys** are in the same database (`PersistKeysToDbContext`), so every replica, and every restart,
  shares one key ring. In Azure each key is wrapped with the Key Vault key in `Bff:DataProtection:KeyVaultKeyUri`
  (`ProtectKeysWithAzureKeyVault`, with the BFF's managed identity), so a copy of the database decrypts nothing, and
  the Container Apps platform's own key ring is turned off (#60).
- **Lifetimes** (ADR-018 §1): 30 minutes idle (sliding), 8 hours absolute, whatever the activity. Both are settings.
- **Refresh.** On each request, when the access token expires within a minute, `SessionCookieEvents` refreshes it
  with the refresh token and stores the new tokens in the ticket. If the identity provider refuses (the session was
  ended there, or the refresh token expired), the BFF ends the session: API calls get `401`, navigations sign in again.
- **Claims.** The session keeps `sub`, `name`, `preferred_username`, `roles` and the identity provider's session ID
  `sid` from the validated ID token, nothing else.

## OpenID Connect

Confidential client `carebridge-bff` locally, the `CareBridge <env> BFF` app registration in Entra External ID (client
secret from the AppHost: an Aspire secret parameter locally, a Key Vault reference in Azure that `infra/entra` fills,
#60). Authorization code flow, PKCE `S256`, `response_mode=query`, scopes `openid profile` (plus `offline_access` with
Entra, which issues refresh tokens only then),
`SaveTokens`, the user's claims from the ID token (no UserInfo call). With Keycloak the handler uses pushed
authorization requests (PAR) automatically, because the discovery document advertises them. The authority's
metadata must be fetched over HTTPS except where the AppHost sets `Bff:RequireHttpsMetadata=false` (local Keycloak).

## One token per audience

`Tokens/AudienceTokenProvider` gets one access token per context with standard token exchange (RFC 8693, Keycloak
26.2+): `grant_type=urn:ietf:params:oauth:grant-type:token-exchange`, the session's access token as `subject_token`,
and both `scope=<audience>` and `audience=<audience>` (the realm exposes each audience as an optional client scope;
see [local development](../../../docs/developer/local-development.md#how-the-realm-is-built)). Tokens are cached in
memory per audience and per SHA-256 of the session's access token, until 30 seconds before they expire, so a refresh
or a different user never reuses one.

Entra External ID has no token exchange. With `Bff:IdentityProvider=EntraExternalId` the provider redeems the session's
refresh token (`grant_type=refresh_token`) for the API's delegated scope, `Bff:ApiScopeTemplate` with `{audience}`
replaced, `api://<tenant ID>/<audience>/access_as_user` (#60, [identity](../../../docs/architecture/identity.md)); the
cache is the same.

## CSRF, redirects and headers

- **`X-CSRF: 1`** is required on every request to `/api`, `/fhir` and `/bff`, except the browser navigations `/bff/login` and
  `/bff/logout/end-session` and the OIDC callbacks. A missing header is `401` ProblemDetails (ADR-018 §1). A cross-site
  page cannot send the header without a CORS preflight, which the BFF never grants; `SameSite=Strict` is the second
  layer. The one other exception is the live hub's WebSocket upgrade, which a browser cannot give a header: it must
  carry the BFF's own `Origin` instead (`403` otherwise), and it needs the connection token of a negotiate request that
  did carry the header.
- **No redirects for API calls.** An unauthenticated request to `/api`, `/fhir` or `/bff` gets `401` ProblemDetails, an
  authenticated one without access `403`. Only page navigations are redirected to the sign-in.
- **What the proxy forwards** (legacy finding F13): method, path, query, body and the other request headers pass
  through unchanged. The browser's `Cookie`, `Authorization` and `X-CSRF` are removed; the BFF adds the context token
  and `X-Forwarded-For`, `-Proto`, `-Host` and `-Prefix`. From the response, `Set-Cookie` is removed on API routes, so
  a service can never set a cookie on the BFF's origin.
- **`Location` on context routes** (#66): a context answers a create with its own path (`201`,
  `Location: /api/v1/cases/42`), but the browser reaches it as `/api/<context>/...`. The `ContextLocationPrefix`
  response transform (`Proxy/ContextLocationTransform.cs`, added to every v2 context route by `ProxyRoutes`) rewrites
  a relative `Location` that starts with `/api/` to the route's prefix: `/api/care-management/v1/cases/42`. Absolute
  URLs, other paths and a `Location` that already has the prefix pass unchanged.
- **Security headers** on every response (`Security/SecurityHeadersMiddleware`):

  | Header | Value |
  |---|---|
  | `Content-Security-Policy` | `default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self' data:; connect-src 'self'; manifest-src 'self'; worker-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'; upgrade-insecure-requests` |
  | `X-Content-Type-Options` | `nosniff` |
  | `X-Frame-Options` | `DENY` |
  | `Referrer-Policy` | `no-referrer` |
  | `Permissions-Policy` | every powerful feature off (camera, geolocation, microphone, payment, USB, ...), `fullscreen=(self)` |
  | `Cross-Origin-Opener-Policy`, `Cross-Origin-Resource-Policy` | `same-origin` |
  | `Cross-Origin-Embedder-Policy` | `require-corp` (#93) |
  | `Strict-Transport-Security` | `max-age=31536000; includeSubDomains`, outside Development and never for loopback hosts (`UseHsts`) |
  | `Cache-Control` | `no-store` on `/api`, `/fhir` and `/bff` responses that set no policy of their own (#93) |

  While the BFF proxies the Vite dev server (Aspire run mode only), the CSP also allows `'unsafe-inline'` scripts and
  styles for React Refresh and Vite's injected CSS, and drops `upgrade-insecure-requests`.
- **Limits.** Request bodies over `Bff:MaxRequestBodySize` (1 MiB) are `413`. A fixed-window rate limit per user
  (`sub`; the IP address before sign-in) of 300 requests a minute applies to `/api`, `/fhir` and `/bff`; over it, `429`
  ProblemDetails with `Retry-After`.

## SPA hosting

- **Published:** the files in `Bff:Spa:RootPath` (`wwwroot`, filled by the AppHost's `PublishWithContainerFiles`).
  `/assets/*` (hashed names) is `Cache-Control: public, max-age=31536000, immutable`; `index.html` and other files are
  `no-cache`. Paths without an extension fall back to `index.html` (TanStack Router); a missing file is `404`.
- **Aspire run mode:** `Bff:Spa:DevServerAddress` points at the `web` resource. Every path that is not `/api`, `/bff`,
  or a health endpoint is proxied to it, the HMR WebSocket included, so the app and hot reload run on
  https://localhost:7100.
- The SPA shell is anonymous on purpose: after the sign-in, the identity provider's redirect is a cross-site
  navigation, on which the browser does not send a `SameSite=Strict` cookie. The SPA then calls `/bff/user`, a
  same-site request that carries it.

## Configuration

Section `Bff` (`Configuration/BffOptions.cs`, validated at startup by `BffOptionsValidator`). The AppHost sets
everything as environment variables; there is no secret in `appsettings.json`.

| Key | Default | Set by |
|---|---|---|
| `Authority` | none, required | AppHost: Keycloak's realm locally, parameter `bff-oidc-authority` in Azure |
| `ClientId` | `carebridge-bff` | AppHost: parameter `bff-oidc-client-id` in Azure |
| `ClientSecret` | none, required | AppHost: parameter `keycloak-bff-secret` locally, Key Vault secret `bff-oidc-client-secret` (reference) in Azure |
| `IdentityProvider` | `Keycloak` | AppHost: `EntraExternalId` in Azure |
| `ApiScopeTemplate` | none (the audience is the scope) | AppHost: `api://{entra-tenant-id}/{audience}/access_as_user` in Azure; required with Entra |
| `DataProtection:KeyVaultKeyUri` | none (keys unwrapped) | AppHost: the Key Vault key `bff-dataprotection` in Azure |
| `RequireHttpsMetadata` | `true` | AppHost: `false` for local Keycloak |
| `SessionIdleTimeout`, `SessionAbsoluteLifetime` | `00:30:00`, `08:00:00` | |
| `TokenRefreshThreshold` | `00:01:00` | |
| `Contexts:{name}:Address`, `:Audience` | `https+http://{name}`, `carebridge-{name}` | AppHost: `bff.WithContextRoute(api)` per context (M3) |
| `Spa:DevServerAddress` | none (serve `RootPath`) | AppHost, run mode only |
| `Spa:RootPath` | `wwwroot` | |
| `RateLimiting:PermitLimit`, `:Window` | `300`, `00:01:00` | |
| `MaxRequestBodySize` | `1048576` | |
| `AccessAudit:Window`, `:QueueCapacity` | `00:05:00` (at most an hour; `00:00:00` audits every read), `10000` | |
| `Resilience:Timeout` | `00:00:30` | How long a proxied call may wait for a context's response headers ([Context resilience](#context-resilience)) |
| `DemoSignIn:Enabled` | `false` | AppHost, run mode only, with `AppHost:DemoSignIn` (default `true`). Allowed only in the `Development` environment with Keycloak; the BFF does not start otherwise |
| `DemoSignIn:Personas:{key}:UserName`, `:Password` | none | AppHost, run mode only: each persona's Keycloak user name and its secret parameter (`keycloak-cora-password`, …); keys in kebab case (`dr-lee`) |
| `Resilience:FailureRatio`, `:MinimumThroughput`, `:SamplingDuration`, `:BreakDuration` | `0.5`, `10`, `00:00:30`, `00:00:15` | The per-context circuit breaker |

`ConnectionStrings:bff-db` comes from the AppHost's database reference. `ConnectionStrings:messaging` comes from
`bff.WithLiveUpdates(messaging)` and `bff.WithAccessAuditing(messaging)`: the emulator's connection string locally, the
namespace's endpoint in Azure (the BFF's managed identity: Data Receiver for the live feed, Data Sender for the access
events). Without it the hub runs but nothing feeds it, and access auditing is off with a warning (the component tests).

## Demo sign-in

The demo's one-click sign-in (#100, `Demo/`): the SPA's landing page offers a card per persona, and a press signs the
persona in without typing a password. It is off by default and exists only where the AppHost turns it on, for a local
demo run (`AppHost:DemoSignIn`, [local development](../../../docs/developer/local-development.md#running-the-demo)).

- **The same flow as `/bff/login`.** `POST /bff/demo/sign-in` runs the OIDC handler's challenge, with state, nonce,
  PKCE `S256`, PAR when Keycloak offers it, and `login_hint` set to the persona's user name (an
  `AuthenticationProperties` item that `OnRedirectToIdentityProvider` turns into the parameter). The challenge's
  correlation and nonce cookies go to the browser on the answer, as on a `/bff/login` redirect.
- **The BFF fills in the login form.** Instead of redirecting the browser, `DemoLoginAgent` opens the authorization
  URL, reads Keycloak's login form (`#kc-form-login`) and posts the persona's user name and password, with its own
  short-lived cookies, then stops at the redirect to `/signin-oidc` and returns it as `redirectUrl`. Every request
  stays on the authority's origin (scheme, host and port), with at most 8 steps and a 15-second timeout.
- **The browser finishes the sign-in.** It navigates to `redirectUrl`; the handler checks the state, the correlation
  and nonce cookies and the PKCE verifier, redeems the code and creates the session exactly as after a typed sign-in.
  No password and no token is ever in an answer to the browser, and the session cookie is the usual `__Host-` cookie.
- **Off means absent.** With `DemoSignIn:Enabled` false nothing is mapped: both paths fall to the `/bff` catch-all
  (`401` before a sign-in, `404` after), and no persona password is configured. With it on,
  `BffDemoSignInValidator` refuses to start the BFF outside `Development`, with Entra External ID, without personas,
  or with a persona missing its user name or password. The Azure publish model sets no `Bff__DemoSignIn__*` setting
  (`AppHostAzurePublishTests`).
- **Login CSRF.** The sign-in is a `POST` that needs `X-CSRF: 1`, which a cross-site form or a simple request cannot
  send, so another site cannot sign a visitor in as a persona. `409` while signed in: the persona switcher signs out
  first.

The threat model covers it as its own entry point
([threat model](../../../docs/security/threat-model.md), "Demo sign-in").

## Access auditing

The BFF records who read which patient case (#85, [audit-log.md](../../../docs/architecture/audit-log.md), section 7).
`AccessAudit/PatientRecordAccessMiddleware` runs in the proxy pipeline, before the token exchange: when a `GET` matches
one of the case-scoped routes in `AccessAudit/AuditedReads.cs` (the REST reads of one case, and the FHIR export's
searches by `patient:identifier`, #115) and the API answers `2xx`, it publishes
`PatientRecordAccessed` with the reader's user id (`SubjectUserIds.FromSubject(sub)`), the case id, the route template
(never the URL as sent), a purpose code from the role (`AccessPurposes`) and the time.

- **One per user and case per window** (`AccessWindow`, `Bff:AccessAudit:Window`, 5 minutes): a case page's many reads
  are one record. In memory, per replica.
- **Not audited:** lists without a case, reads of one item by its own id (the FHIR reads by id included), the audit
  API, writes.
- **Delivery** (`AccessEventPublisher.cs`): the request only queues the event in a bounded channel
  (`Bff:AccessAudit:QueueCapacity`); a background service sends batches to the topic
  `carebridge.audit.patient-record-accessed.v1` in the wire format of the contexts' outboxes, retries with back-off and
  flushes on shutdown. It shares the BFF's one Service Bus client, and so its one AMQP connection, with the live feed
  (`BffServiceBus`): the emulator refuses connections beyond a small quota. No outbox: a crash loses the queue, a full queue drops (counted, and logged at most once a
  minute). The counter `carebridge.bff.access_audit.events` (meter `CareBridge.Bff.AccessAudit`) counts events by
  outcome: `published`, `aggregated`, `dropped`, `failed`.
- **The contract** is `Audit.Contracts.PatientRecordAccessed`; the BFF may not reference it, so `AccessAudit/AccessEvents.cs`
  holds a copy, and `tests/Bff.Tests` compares the two field by field and the route table with the OpenAPI contracts.

## Live updates

The SignalR hub `/bff/hubs/live` (`Live/`, #81, [ADR-020](../../../docs/decisions/020-live-updates-signalr-in-the-bff.md))
tells the SPA that something changed, and the SPA re-reads it through the APIs. Pushes carry ids, a change name and a
severity or priority, never PHI. The hub has no hub methods: clients cannot invoke anything or send to a group.

- **Who connects:** a session (the cookie), like every `/bff` endpoint; `401` without. The negotiate and long-polling
  requests carry `X-CSRF: 1`; the WebSocket upgrade carries the BFF's own `Origin`. Server-sent events are off. A
  connection ends when its session ticket expires, and the SPA reconnects through a new, authenticated negotiate.
- **Groups** (`Live/LiveGroups.cs`), joined when the user connects: `user:<sub>`, `user-id:<id>` (the id integration
  events carry for a user, `SubjectUserIds.FromSubject(sub)`) and `role:<Role>` for each role.
- **Routing** (`Live/LiveEventRouter.cs`), by permission through `RolePermissions.RolesWith`, never a role list:

  | Event | Client method | To |
  |---|---|---|
  | alert raised, acknowledged, resolved, escalated | `alertChanged` `{ change, alertId, caseId, severity, observationId? }` | roles with `alerts.read` |
  | notification sent, in-app | `notificationReceived` `{ notificationId, alertId?, caseId? }` | `user:<recipientUserKey>` |
  | notification sent, e-mail | (none) | |
  | task created, status changed | `taskChanged` `{ change, taskId, caseId, priority?, status? }` | roles with `coordination.read` |
  | task assigned | `taskChanged` `{ change, taskId, caseId, priority }`, and with `assignedToYou: true` | roles with `coordination.read`; `user-id:<assigneeUserId>` |

  Severity, priority and status are written as the context APIs write them (`critical`, `inProgress`); absent fields are
  left out, never `null`.
- **The feed** (`Live/LiveEventListener.cs`): one `ServiceBusProcessor` per topic on the subscription `bff`, which the
  AppHost declares. No Wolverine and no inbox: a lost push is repaired by the SPA, which invalidates everything when it
  reconnects and keeps a safety-net poll. Peek-lock with auto-complete; a malformed body is dead-lettered. The BFF may
  not reference a context's Contracts project, so it reads only the fields it pushes, and `tests/Bff.Tests` checks the
  topics and fields against the real contracts. The counter `carebridge.bff.live.pushes` (meter `CareBridge.Bff.Live`)
  counts pushes by client method.
- **Tracing** (`Live/LiveTracing.cs`, #301): each message is a consumer span `process <topic>` in the trace of the span
  that published the event (Wolverine's `parent-id`, else `traceparent` or `Diagnostic-Id`), and each push a
  `push <method>` span under it with the client method and the audience: role groups by name, a user's group only as
  `user` or `user-id`. The source `CareBridge.Bff.Live` is exported by ServiceDefaults' `CareBridge.*` registration
  ([developer guide](../../../docs/developer/observability.md#the-bffs-live-relay)).
- **One replica in Azure** (`maxReplicas: 1`): connections and events must meet in one process until Azure SignalR
  Service replaces self-hosting (ADR-020 says when and how).

### Context resilience

A slow or failing context must not tie up the BFF or make the SPA wait (#92). Every proxied call to a context has:

- **A timeout.** YARP gives up when the context has not sent its response headers within `Bff:Resilience:Timeout`
  (`ActivityTimeout` of the context's cluster) and the BFF answers `504` "Service timed out". A context that cannot be
  reached at all gets `502` "Service unreachable". Both are RFC 9457 problems with the `traceId`.
- **A circuit breaker per context** (`ContextCircuitBreakerMiddleware`, Polly). Timeouts, connection failures and
  `5xx` answers count as failures; `4xx` answers do not. When at least half of the calls in the sampling window
  (and at least `MinimumThroughput` of them) failed, the circuit opens for `BreakDuration`: calls to that context are
  answered at once with `503` "Service temporarily unavailable", with `Retry-After` and `Cache-Control: no-store`,
  without reaching the context. After the break one call goes through (half-open); if it succeeds, the circuit closes.
  Each context has its own circuit, so a slow monitoring API does not affect care-management.

`tests/Bff.Tests/ContextResilienceTests.cs` drives this with the chaos strategies of the service defaults
(`Chaos:*`, [observability guide](../../../docs/developer/observability.md#7-chaos-strategies-tests-only)), which the BFF
wraps around its proxy's handler to the contexts when chaos is on: injected latency opens the circuit, the open
circuit answers fast, and the circuit closes once the latency is gone.

### Adding a context

When a context ships (M3), add one line to the AppHost:

```csharp
bff.WithContextRoute(careManagement.Api);   // /api/care-management/... with audience carebridge-care-management
```

The route, the cluster and the audience follow from the name. The context's `WithCareBridgeIdentity(identity)` makes it
accept the exchanged tokens (#50).

### FHIR routes

The FHIR R4 facade ([ADR-022](../../../docs/decisions/022-fhir-r4-facade-with-the-firely-sdk.md), #114, #115) gives a
FHIR client one base, `/fhir/r4`, whose paths different contexts serve. `Proxy/FhirRoutes.cs` is the table: each row is
a path template under the base and the context that serves it.

| Path | Context | What |
|---|---|---|
| `/fhir/r4` | care-management | `POST`: the FHIR transaction interaction, a discharge Bundle |
| `/fhir/r4/metadata` | care-management | `GET`: the CapabilityStatement |
| `/fhir/r4/Bundle` | care-management | `POST`: the same discharge intake |
| `/fhir/r4/CarePlan/{**rest}` | care-management | `GET`: a care plan by id, and the search (the catch-all also matches `/fhir/r4/CarePlan`) |
| `/fhir/r4/Task/{**rest}` | coordination | `GET`: a task by id, and the search |
| `/fhir/r4/Observation/{**rest}` | monitoring | `GET`: a reading by id, and the search |

`ProxyRoutes.Build` adds a route per row whose context is in `Bff:Contexts`, to that context's cluster with its
audience and circuit breaker, like its `/api` route. The path is forwarded unchanged: each context maps its part of
the facade at `/fhir/r4` too (care-management: [FHIR facade](../../Contexts/CareManagement/README.md#fhir-r4-facade);
the export: [CarePlan](../../Contexts/CareManagement/README.md#fhir-export-careplan),
[Task](../../Contexts/Coordination/README.md#fhir-export-task),
[Observation](../../Contexts/Monitoring/README.md#fhir-export-observation)).
`/fhir` is treated as an API path everywhere else: session, `X-CSRF: 1`, `401`/`403` instead of redirects, the rate
limit, `no-store`, and a `404` ProblemDetails for a path no row claims. The BFF's own errors (`401`, `404`, `413`,
`429`, `502` to `504`) stay ProblemDetails; the facade's are FHIR `OperationOutcome`s. No AppHost change is needed:
the rows of a context appear with its `WithContextRoute`.

A context that serves more of the facade adds its rows to the table; a path belongs to one context, so a FHIR client
sees one server. Care-management's CapabilityStatement (`metadata`) describes the whole base, every exported type
included. `FhirRouteTests` covers the forwarding to each context, the CSRF and session rules and the `404` (also for a
type whose context is not configured). The export's searches are audited case reads (see
[Access auditing](#access-auditing)).

## Running and testing

`aspire run` starts the BFF on https://localhost:7100 (`AppHost:BffUrl`) with the realm, the SPA and the contexts;
see [local development](../../../docs/developer/local-development.md#signing-in-through-the-bff).

- `tests/Bff.Tests` (no Docker): the BFF in memory against a fake OIDC provider (`FakeOidcProvider`, a real Kestrel
  server with discovery, JWKS, PKCE checks, refresh, token exchange, revocation and end session) and an echo API. It
  covers the cookie, login and callback, `/bff/user`, logout, refresh, the ticket store, CSRF, the proxy and the
  headers it forwards, security headers, body and rate limits, SPA hosting and the dev-server proxy, the options
  validator, the `EndpointAuthorizationAudit` allow-list and the Entra External ID mode (`EntraExternalIdTests`: a refresh
  token redeemed per API scope, `offline_access`, the Key Vault-wrapped key ring). The live hub: the event routing on
  the real contracts (`LiveEventRouterTests`) and the hub with the .NET SignalR client over long polling and WebSockets
  (`LiveHubTests`: session, `X-CSRF`, `Origin`, groups, no client invocations). Access auditing: which proxied reads
  publish what (`AccessAuditTests`), the window (`AccessWindowTests`), the wire format against the contract
  (`AccessEventWireFormatTests`) and the route table against the OpenAPI contracts and the FHIR routes
(`AuditedReadsTests`).
- `tests/Bff.Tests/DemoSignInTests.cs` (no Docker): the demo sign-in against the fake provider's Keycloak-like login
  form: the personas listed, the form filled in on the server with `login_hint`, the callback creating the session,
  `X-CSRF` required, unknown personas, non-local return URLs, a wrong password (`502`, no session) and `409` while
  signed in; with the flag off, the paths answer `401`/`404`, set no cookie and reach no identity provider; and the
  validator (the BFF does not start with the flag on in `Production`).
- `tests/Bff.Integration.Tests` (Docker): the BFF against the real Keycloak realm and PostgreSQL. Every persona signs
  in through the Keycloak login form; it checks `/bff/user`, a token exchanged per context audience, the logout at
  Keycloak, and that sessions and Data Protection keys are in the database. Every persona signs in with the demo
  sign-in through the real login form too, and the BFF without the flag has no demo paths. `LiveHubKeycloakTests`: anonymous callers
  are refused, each persona joins its own user groups and its role's group only, a user receives only their own
  notifications, and the auditor (no `alerts.read`) receives no alert.
- `tests/e2e/tests/monitoring/live-alerts.spec.ts`: an alert raised while the queue is open appears without a reload
  within 2 seconds, through the whole system. `tests/e2e/tests/audit/access-audit.spec.ts`: Dr. Lee opens a case and
  Ava finds the one access record in the audit log.
- `tests/CareBridge.AppHost.Tests`: how the AppHost wires the BFF (`AppHostBffModelTests`) and, in the smoke test,
  that `/bff/login` on the running AppHost redirects to the realm.
- `tests/Bff.Tests/ContextResilienceTests.cs` (no Docker): the timeout, the circuit breaker and its problems
  ([Context resilience](#context-resilience)), and that chaos cannot be switched on in Production.

## Not done here

- **Entra External ID in a real tenant**: the code path and `infra/entra` exist (#60) as a reference and are verified
  locally; this project does not deploy to Azure, so they have not run against a real tenant (out of scope); see
  [identity](../../../docs/architecture/identity.md#not-verified-against-real-azure-out-of-scope).
- **Deployment** and migrators as Container Apps jobs: #59. The container image, with the SPA in `wwwroot`, its SBOM
  and provenance are built by #58 ([container images](../../../docs/deployment/container-images.md)).
- **End-to-end tests** in a browser (Playwright): #56.
- The token cache and the end-session handles are in memory per replica. With more than one replica, a token is
  exchanged once per replica, and the end-session handle must be redeemed on the replica that issued it, which the
  Container Apps ingress does not guarantee without session affinity. Moving both to the database or a distributed
  cache is a follow-up if the BFF scales out.
