# Threat Model (STRIDE)

**Document type:** Security record
**Status:** Living document. Review it in every pull request that adds an element, a trust boundary or a data flow, and
before each release.
**Last updated:** 2026-12-06
**Related:** [#93](https://github.com/artemsemdev/CareBridge/issues/93), [ASVS 5.0 Level 2 checklist](asvs-l2.md),
[Security and Compliance](../architecture/security-and-compliance.md), [Identity](../architecture/identity.md),
[Audit log](../architecture/audit-log.md), [ADR-016](../decisions/016-messaging-wolverine-outbox.md),
[ADR-018](../decisions/018-identity-oidc-bff.md), [ADR-020](../decisions/020-live-updates-signalr-in-the-bff.md),
[ADR-022](../decisions/022-fhir-r4-facade-with-the-firely-sdk.md),
[Secret scan 2026-12](secret-scan-2026-12.md)

This is the threat model of CareBridge v2 as built: the BFF, the six bounded contexts, Service Bus, PostgreSQL, the
identity provider, the device ingestion path, the FHIR R4 facade (intake and export) and the audit chain. It uses STRIDE per element: for each element of the
data-flow diagram, the threats of the categories that apply to it, the mitigation with evidence (code, tests,
configuration), the residual risk and the status. Every claim of "mitigated" points at the code or the test that
shows it; where there is no such evidence the threat is "partial" or "accepted", not "mitigated".

The [ZAP baseline scan](#7-zap-baseline-scan) covers the browser-facing surface dynamically; the
[ASVS 5.0 Level 2 checklist](asvs-l2.md) covers the requirements one by one.

---

## 1. Scope and assumptions

- **Synthetic data only** ([ADR-010](../decisions/010-synthetic-data-only.md)). The data is treated as if it were PHI
  (protected health information), so the controls are designed for PHI, but a breach exposes no real person.
- **What runs.** Locally and in CI the Aspire AppHost runs everything: Keycloak as the identity provider, the Service
  Bus emulator, PostgreSQL 18, Mailpit. Azure (Container Apps, Entra External ID, Key Vault, PostgreSQL Flexible
  Server, Service Bus) is a reference generated from the AppHost and **never deployed** ([azure.md](../deployment/azure.md)).
  Threats that exist only in Azure are listed with the controls in the templates; they are verified by template and
  model tests, not by a running environment.
- **Owner.** CareBridge has one maintainer, who owns every element and every accepted risk below. "Owner" in the
  tables names the component whose code holds the control.
- **Out of scope:** physical and host security of a developer's machine, the GitHub platform itself, Azure platform
  vulnerabilities, denial of service beyond application-level limits (no DDoS protection plan), social engineering.

### Assets

| Asset | Why it matters | Where it lives |
|---|---|---|
| A1 Patient-related records (cases, care plans, observations, alerts, tasks, appointments) | Confidentiality and integrity of (synthetic) PHI | One PostgreSQL database per context |
| A2 User sessions and tokens (BFF session, access, refresh and ID tokens) | Whoever holds them acts as the user | BFF database (encrypted tickets), BFF memory (per-audience token cache) |
| A3 Credentials and keys (client secrets, persona passwords, Data Protection key ring, IdP signing keys) | Forge sessions or tokens | Aspire parameters / user secrets locally; Key Vault in Azure; BFF database (key ring); Keycloak |
| A4 Audit trail | Accountability: who did and read what | Audit database, hash-chained |
| A5 Integration events | Drive every cross-context workflow | Service Bus, outbox and inbox tables |
| A6 Availability of the care workflow | Missed alerts delay care | All runtime elements |
| A7 Source, pipeline and images | A compromised build compromises everything | GitHub, GHCR |

---

## 2. Data-flow diagram and trust boundaries

```mermaid
flowchart LR
    subgraph TB0["TB0: Internet / user device (untrusted)"]
        user(["User (persona)"])
        browser["Browser + SPA<br/>(session cookie only)"]
    end

    subgraph TB1["TB1: BFF (public ingress, TLS)"]
        bff["BFF<br/>OIDC client, cookie session,<br/>YARP proxy, SignalR hub"]
        bffdb[("bff-db<br/>sessions, key ring")]
    end

    subgraph TB2["TB2: Identity provider"]
        idp["Keycloak (local) /<br/>Entra External ID (Azure)"]
    end

    subgraph TB3["TB3: Context services (internal ingress only)"]
        apis["Context APIs<br/>care-management, monitoring, coordination,<br/>notifications, audit, insights"]
    end

    subgraph TB4["TB4: Data plane"]
        dbs[("PostgreSQL<br/>one database per context")]
        sb{{"Service Bus<br/>topics / subscriptions"}}
    end

    subgraph TB5["TB5: Machine clients (run mode only)"]
        sim["Device simulator<br/>(client credentials)"]
    end

    smtp["Mailpit (local) /<br/>Azure Communication Services"]

    user --> browser
    browser -- "DF1 HTTPS: cookie + X-CSRF" --> bff
    browser -- "DF13 HTTPS: FHIR Bundle and reads, cookie + X-CSRF" --> bff
    browser -- "DF2 HTTPS: sign-in form (navigation)" --> idp
    bff -- "DF3 code + PKCE, token exchange / refresh" --> idp
    bff -- "DF4 HTTP(S): Bearer token per audience (/api and /fhir/r4)" --> apis
    bff --- bffdb
    apis -- "DF5 SQL (own DB only)" --> dbs
    apis -- "DF6 AMQP: integration events (outbox / inbox)" --> sb
    sb -- "DF7 live-update events" --> bff
    bff -- "DF8 PatientRecordAccessed" --> sb
    bff -. "DF12 demo sign-in: login form (run mode only)" .-> idp
    sim -- "DF9 client credentials" --> idp
    sim -- "DF10 HTTP: observation batches (Bearer)" --> apis
    apis -- "DF11 SMTP: notification e-mail" --> smtp
    apis -. "JWKS / discovery" .-> idp
```

| Boundary | Crosses it | Trust rule |
|---|---|---|
| TB0 → TB1 | DF1, DF13 | Nothing from the browser is trusted: a session cookie (`__Host-`, `HttpOnly`, `Secure`, `SameSite=Strict`) plus `X-CSRF: 1` on every `/api`, `/fhir` and `/bff` request; deny by default; security headers on every response |
| TB0 → TB2 | DF2 | The user authenticates at the identity provider only; the BFF never sees a password typed by a user |
| TB1 → TB2 | DF12 | The demo sign-in (#100), local demo runs only: the BFF posts a synthetic persona's password, from an Aspire secret parameter, to the identity provider's login form, on the authority's origin only. Off by default; the BFF refuses it outside `Development` and with any provider but Keycloak; the Azure model never sets it |
| TB1 → TB2 | DF3 | Confidential client (secret from an Aspire parameter / Key Vault), PKCE S256, exact redirect URIs |
| TB1 → TB3 | DF4 | Zero trust: every context validates the JWT (signature, `iss`, `aud` = its own audience, `azp` = the BFF, lifetime). Network location is never trusted |
| TB3 → TB4 | DF5, DF6 | Each context uses its own database and its own subscriptions; in Azure, managed identities, no secrets |
| TB4 → TB1 | DF7 | The BFF reads its own subscription; events carry ids, no PHI |
| TB5 → TB2/TB3 | DF9, DF10 | A machine token with an application role only, accepted only from the configured machine client |

### Elements

| ID | Element | Kind | Code |
|---|---|---|---|
| E1 | Browser and SPA | External entity / client | [`src/Frontend`][spa] |
| E2 | BFF | Process | [`src/Bff/CareBridge.Bff`][bff] |
| E3 | BFF session store and key ring | Data store | [`DatabaseTicketStore`][ticketstore], `bff-db` |
| E4 | Identity provider | External process | [`carebridge-realm.json`][realm], [`infra/entra`][entra] |
| E5 | Context APIs | Processes | [`src/Contexts`][contexts], [`BuildingBlocks.Security`][security-bb], [`BuildingBlocks.Api`][api-bb] |
| E6 | PostgreSQL databases | Data stores | [`BuildingBlocks.Data`][data-bb] |
| E7 | Service Bus (topics, outbox, inbox) | Data flow / store | [`BuildingBlocks.Messaging`][messaging-bb] |
| E8 | Device ingestion path | Data flow | [`RecordObservationBatchEndpoint`][obs-batch], [`tools/DeviceSimulator`][simulator] |
| E9 | Audit chain | Data store / process | [`Audit.Domain/Chain`][audit-chain], [audit-log.md](../architecture/audit-log.md) |
| E10 | E-mail notifications | Data flow | [`NotificationTemplates`][templates], [`SmtpEmailSender`][smtp] |
| E11 | Build and release pipeline | External process | [`.github/workflows`][workflows] |
| E12 | FHIR R4 facade: intake and read-only export | Data flow / process | [`Proxy/FhirRoutes`][fhir-routes] (BFF), [`CareBridge.BuildingBlocks.Fhir`][fhir-block], [`Features/Fhir`][fhir-facade] and [`Features/FhirIntake`][fhir-intake] (care-management), `Features/FhirExport` (care-management, coordination, monitoring) |

---

## 3. STRIDE per element

Status: **Mitigated** (controls in place with evidence, residual risk low), **Partial** (some controls, a known gap),
**Accepted** (residual risk accepted with a reason, section 5), **Open** (needs work; follow-up in section 6).

### E1 Browser and SPA

| ID | STRIDE | Threat | Mitigation and evidence | Residual risk | Status |
|---|---|---|---|---|---|
| T-E1-1 | S | Cross-site request forgery: another site makes the browser call `/api` with the session | `SameSite=Strict` cookie; `X-CSRF: 1` required on every `/api`, `/fhir` and `/bff` request, which a cross-site page cannot send without a CORS preflight the BFF never grants ([`CsrfHeaderMiddleware`][csrf]; [`CsrfTests`][csrf-tests]) | None known | Mitigated |
| T-E1-2 | T, E | Cross-site scripting runs script in the app's origin | React escapes output; no `dangerouslySetInnerHTML`, `eval`, `innerHTML` in `src/Frontend/src`; strict CSP without inline or third-party script (`script-src 'self'`, `object-src 'none'`, `base-uri 'none'`) ([`SecurityHeadersMiddleware`][headers]; [`SpaHostingTests`][spa-tests]); tokens are not reachable from JavaScript (`HttpOnly`, server-side tokens) | `style-src 'unsafe-inline'` (Radix, Sonner): CSS injection could restyle the page but run no script (section 5, R5) | Mitigated |
| T-E1-3 | I | Clickjacking / framing | `frame-ancestors 'none'`, `X-Frame-Options: DENY` ([`SpaHostingTests`][spa-tests]) | None known | Mitigated |
| T-E1-4 | I | Sensitive API responses kept in the browser cache or a shared cache | `Cache-Control: no-store` on every `/api`, `/fhir` and `/bff` response without its own policy (#93, [`SecurityHeadersMiddleware`][headers], test `ProxiedApiResponses_CarryTheSecurityHeaders_AndLoseTheDownstreamStackAndCookies`); `index.html` `no-cache` | None known | Mitigated |
| T-E1-5 | I | Cross-origin leaks (Spectre-class, opener, referrer) | COOP `same-origin`, CORP `same-origin`, COEP `require-corp` (#93), `Referrer-Policy: no-referrer`, restrictive `Permissions-Policy` ([`SpaHostingTests`][spa-tests]) | None known | Mitigated |
| T-E1-6 | S | Open redirect after sign-in or from a notification link | `returnUrl` and notification links must be local (`BffPaths.IsLocalUrl`; [`session.ts`][spa-session]; `Login_IgnoresANonLocalReturnUrl_AndReturnsToTheRoot` in [`SessionTests`][session-tests]) | None known | Mitigated |
| T-E1-7 | I | Data left on a shared device after sign-out | Only the theme preference is in `localStorage`, and in a demo two non-secret flags in `sessionStorage` (the tour to start, the persona to switch to; [`demo-session.ts`][spa-demo-session]); sign-out is a full-page navigation, which drops the in-memory React Query cache; `no-store` on API responses | No `Clear-Site-Data` header on logout | Mitigated |

### E2 BFF

| ID | STRIDE | Threat | Mitigation and evidence | Residual risk | Status |
|---|---|---|---|---|---|
| T-E2-1 | S | Session hijacking: a stolen or guessed cookie | 256-bit random opaque key (`RandomNumberGenerator`), stored only as its SHA-256; `__Host-` cookie, `HttpOnly`, `Secure`, `SameSite=Strict`; idle 30 min, absolute 8 h ([`DatabaseTicketStore`][ticketstore]; `SignIn_SetsTheHostPrefixedSessionCookie_HttpOnlySecureStrict_AndReturnsToTheReturnUrl` in [`SessionTests`][session-tests]) | A cookie stolen from an unlocked device works until idle or absolute expiry | Mitigated |
| T-E2-2 | S | Session fixation / login CSRF | New session on every sign-in; OIDC `state` and `nonce` (ASP.NET Core OIDC handler), PKCE S256 (`Login_StartsTheCodeFlow_WithPkceS256_AndNoTokenInTheBrowser`) | None known | Mitigated |
| T-E2-3 | I | Tokens leak to the browser | Tokens stay in the server-side ticket; `/bff/user` returns `sub`, name, roles and permissions only (`User_ReturnsSubNameAndRoles_ForEachPersona_AndNeverAToken`); `Authorization`, `Cookie` and `X-CSRF` are removed before proxying, `Set-Cookie` from a service is dropped ([`ProxyTests`][proxy-tests]) | None known | Mitigated |
| T-E2-4 | E | Anonymous access to a BFF or proxied endpoint | Fallback policy requires a session; the anonymous allow-list is checked by [`EndpointAuthorizationTests`][bff-endpoint-tests]; with the demo sign-in on, its two paths are the only additions (`TheDemoPaths_AreTheOnlyAnonymousEndpointsItAdds` in [`DemoSignInTests`][demo-tests]) | None known | Mitigated |
| T-E2-5 | T | The live hub (SignalR WebSocket) used cross-site | WebSocket upgrade only from the BFF's own origin, `negotiate` needs `X-CSRF` ([`CsrfHeaderMiddleware`][csrf]; [`LiveHubTests`][livehub-tests]); events carry ids only (ADR-020) | None known | Mitigated |
| T-E2-6 | D | Request flooding or large bodies | 1 MiB body limit (`413`), 300 requests a minute per user or IP (`429`) ([`RequestSizeLimitMiddleware`][size-limit], [`BffRateLimiting`][rate-limit]; [`RateLimitTests`][rate-tests]) | Distributed floods beyond one instance's limit; no WAF or DDoS plan (R7) | Accepted |
| T-E2-7 | I | Error details or stack revealed | `UseExceptionHandler` + ProblemDetails; `Server`, `X-Powered-By` removed ([`SpaHostingTests`][spa-tests]) | In the `Development` environment (`aspire run`) the developer exception page is active | Mitigated |
| T-E2-8 | S | Spoofed client IP (`X-Forwarded-For`) to dodge the anonymous rate limit in Azure | Container Apps' Envoy ingress appends the client address and the framework takes the last hop (`ASPNETCORE_FORWARDEDHEADERS_ENABLED`, publish mode only) | The setting trusts every proxy; only Envoy can reach the BFF, so the last hop is Envoy's | Accepted (R8) |
| T-E2-10 | S | Login CSRF through the demo sign-in: another site signs the visitor in as a persona | `POST /bff/demo/sign-in` needs `X-CSRF: 1` like every `/bff` call, so a cross-site form or simple request is refused before the handler ([`CsrfHeaderMiddleware`][csrf]; `SignIn_WithoutTheAntiForgeryHeader_Is401_AndReachesNoIdentityProvider` in [`DemoSignInTests`][demo-tests]); `409` while a session exists, so it never replaces one | None known | Mitigated |
| T-E2-11 | E | The demo sign-in on where it must not be: anyone who reaches the BFF signs in as any persona without a password | Off by default and not mapped when off (the `/bff` catch-all answers `401`/`404`, no persona password is configured; `DemoSignInOffTests`); `BffDemoSignInValidator` stops the BFF from starting with it on outside `Development` or with Entra External ID ([`DemoSignInValidationTests`][demo-tests]); the AppHost sets it in run mode only, and the Azure publish model has no `Bff__DemoSignIn__*` setting ([`AppHostBffModelTests`][apphost-bff-tests], [`AppHostAzurePublishTests`][apphost-publish-tests]) | In a local demo run it is on by design: whoever reaches `https://localhost:7100` can act as any persona | Accepted (R13) |
| T-E2-12 | T, I | The demo sign-in's server-side form fill redirected: a tampered login page makes the BFF send the password, or any request, elsewhere | Every request of `DemoLoginAgent` (the authorization URL, each redirect, the form's action) must be on the authority's scheme, host and port; at most 8 steps, 15-second timeout, no automatic redirects, its own cookies per sign-in; it stops at the BFF's own `/signin-oidc` and returns only that URL ([`DemoLoginAgent`][demo-agent]; [`DemoSignInTests`][demo-tests]) | Parsing Keycloak's login form ties the demo to its markup (`#kc-form-login`); a change breaks the demo sign-in (`502`), not the normal sign-in | Mitigated |
| T-E2-9 | R | A user denies having read a patient record | `PatientRecordAccessed` for case-scoped reads (#85, [audit-log.md §7](../architecture/audit-log.md#7-access-auditing-who-read-which-case)) | Best effort: no outbox in the BFF, events lost if it crashes | Accepted (R6) |

### E3 BFF session store and key ring

| ID | STRIDE | Threat | Mitigation and evidence | Residual risk | Status |
|---|---|---|---|---|---|
| T-E3-1 | I | A database dump yields sessions or tokens | Tickets encrypted with Data Protection; rows keyed by the SHA-256 of the cookie key, so a dump gives no usable cookie ([`DatabaseTicketStore`][ticketstore], [`TicketStoreTests`][ticket-tests]); in Azure every key of the ring is wrapped with a non-exportable Key Vault key ([identity.md](../architecture/identity.md#data-protection-one-key-ring-wrapped-by-key-vault)) | Locally the key ring is stored unwrapped in the same database: a local dump decrypts the tickets | Accepted (R9, local only) |
| T-E3-2 | T | A modified ticket | Data Protection authenticates the ciphertext (AES-256-CBC + HMACSHA256); a tampered ticket fails to unprotect and the session ends | None known | Mitigated |
| T-E3-3 | E | A disabled user keeps a session | Every API call needs a fresh per-audience token from the identity provider; a refused refresh or exchange ends the session (`SessionCookieEvents`, [`TokenRefreshTests`][refresh-tests]). Access tokens live 5 minutes | Up to one access-token lifetime; no "sign out everywhere" and no admin termination in the BFF | Partial (F3) |

### E4 Identity provider

| ID | STRIDE | Threat | Mitigation and evidence | Residual risk | Status |
|---|---|---|---|---|---|
| T-E4-1 | S | Password guessing / credential stuffing against a persona | Keycloak brute-force detection (5 failures, wait growing to 15 min; #93), password policy (15 to 128 characters, not the user name or e-mail, history 3; #93), generated 24-character persona passwords never committed ([`carebridge-realm.json`][realm]; [`CareBridgeIdentityHostingExtensions`][identity-hosting]); Entra External ID in Azure has its own smart lockout | No MFA for the demo personas | Accepted (R1) |
| T-E4-2 | S | Authorization code interception or injection | Confidential client with PKCE S256 required, exact redirect URIs, no implicit or password grant, device and CIBA grants off ([`carebridge-realm.json`][realm]; [`KeycloakRealmTests`][realm-tests]) | None known | Mitigated |
| T-E4-3 | S, E | A token minted for one context replayed against another | One audience per context (token exchange locally, per-API scope in Entra); every API checks `aud` and `azp` ([`ConfigureCareBridgeJwtBearer`][jwt]; [`ZeroTrustServiceTests`][zerotrust-tests], [`EntraExternalIdTokenTests`][entra-tests]) | None known | Mitigated |
| T-E4-5 | I | Persona passwords disclosed by the demo sign-in | The passwords reach the BFF only in a local demo run, as environment variables referencing the generated secret parameters (`WithDemoSignIn`, [`CareBridgeBffHostingExtensions`][bff-hosting]); never in a tracked file, never in an answer (`GET /bff/demo/personas` lists keys only; the sign-in answers with the BFF's callback URL, checked in [`DemoSignInTests`][demo-tests] and `DemoSignIn_SignsThePersonaInThroughKeycloaksLoginForm_WithoutAPasswordOrTokenInTheBrowser` in [`BffKeycloakTests`][bff-keycloak-tests]); not logged | The passwords are in the BFF process's environment during a demo run | Mitigated |
| T-E4-4 | I | Client secret disclosure | Secret is a generated Aspire parameter (user secrets) locally, a Key Vault reference in Azure; never in a tracked file (gitleaks on every PR, [`gitleaks.yml`][gitleaks]) | A developer machine compromise exposes local secrets (out of scope) | Mitigated |

### E5 Context APIs

| ID | STRIDE | Threat | Mitigation and evidence | Residual risk | Status |
|---|---|---|---|---|---|
| T-E5-1 | S | A caller reaches an API directly, bypassing the BFF | Every API validates the JWT itself: RS256 only, signature from the authority's JWKS, `iss`, lifetime, its own `aud`, `azp` = the BFF or a configured machine client; fails to start without them ([`ConfigureCareBridgeJwtBearer`][jwt]; [`ZeroTrustServiceTests`][zerotrust-tests], [`StartupTests`][security-startup-tests]); internal ingress only in Azure (`external: false`) | None known | Mitigated |
| T-E5-2 | E | Function-level privilege escalation | Deny by default; every endpoint declares one permission from the ADR-018 matrix; an authorization-matrix test per context runs every persona against every endpoint and fails on an endpoint without an entry ([`RolePermissions`][role-permissions]; [`AuthorizationMatrixTests`][matrix-tests]) | Misassigned role at the identity provider | Mitigated |
| T-E5-3 | E, I | Object-level access (IDOR): reading or changing another user's items | Inbox scoped to the recipient (`AnotherUsersNotification_IsNotFound_ForEveryOperation`); only the assignee starts or completes a task (`Complete_BySomeoneOtherThanTheAssignee_Returns403WithTheRule`); actor taken from the token only | Any role with `cases.read` reads every case: there is no care-team assignment model | Accepted (R2) |
| T-E5-4 | T | Injection (SQL, template, header) | EF Core LINQ and parameters only; Scriban templates embedded, strict variables, plain text; e-mail built with MimeKit from configured recipients ([`NotificationTemplates`][templates], [`SmtpEmailSender`][smtp]) | None known | Mitigated |
| T-E5-5 | T | Invalid or inconsistent input, lost updates, replays | DataAnnotations + domain validation → 400 ProblemDetails; invalid transitions 409; `If-Match` on `xmin` (428/412); `Idempotency-Key` with a request fingerprint ([`IdempotencyMiddleware`][idempotency], [`ConditionalRequestEndpointExtensions`][if-match]) | Idempotency store is in memory (one replica) | Mitigated |
| T-E5-6 | I | Error details, API documents or internals exposed | ProblemDetails without exception details outside Development (`UnhandledException_OutsideDevelopment_Returns500WithoutExceptionDetails`); OpenAPI and Scalar only in Development (`Documentation_IsNotServedOutsideDevelopment`) and never routed by the BFF | None known | Mitigated |
| T-E5-7 | R | A user denies a change | Every change publishes an integration event with the actor from the token; Audit records it in the hash chain (E9) | Failed authentication and authorization attempts are not logged explicitly | Partial (F1) |
| T-E5-8 | D | Expensive queries or large batches | Cursor pagination with bounded page size; observation batches of 1 to 500; BFF body and rate limits in front | No rate limit inside the APIs (they are reachable only through the BFF in Azure) | Mitigated |

### E6 PostgreSQL databases

| ID | STRIDE | Threat | Mitigation and evidence | Residual risk | Status |
|---|---|---|---|---|---|
| T-E6-1 | I, T | One context reads or changes another's data | One database per context; architecture tests forbid a reference to another context's code ([`tests/Architecture.Tests`][arch-tests]) | One server and, locally, one superuser password; in Azure each app's identity is a PostgreSQL Entra administrator (Aspire's role modules) | Accepted (R3) |
| T-E6-2 | I | Credentials of the databases leak | Generated password parameters locally; Entra tokens, no password, in Azure ([`CareBridgeNpgsqlAuthentication`][npgsql-auth]); `SslMode.Require` for Azure connections | None known | Mitigated |
| T-E6-3 | D | Exhausted connection pools | Capped pools (`BffConnectionPool`), health checks | None beyond platform limits | Mitigated |

### E7 Service Bus, outbox and inbox

| ID | STRIDE | Threat | Mitigation and evidence | Residual risk | Status |
|---|---|---|---|---|---|
| T-E7-1 | S, T | A forged or altered event | Only the contexts hold send rights (Data Sender in Azure, no Manage); the emulator locally has a fixed development key (local only); each consumer validates against its contract types and dead-letters unknown messages ([`CareBridgeMessagingExtensions`][messaging]) | Messages are not signed: anyone with send rights on the namespace can publish any event | Accepted (R4) |
| T-E7-2 | R, T | Replayed or duplicated events | Durable inbox keyed by message id; idempotent handlers ([`InboxTests`][inbox-tests]) | None known | Mitigated |
| T-E7-3 | I | PHI or tokens in events | Contract test `Event_CarriesNoPhi` ([`PhiGuard`][phi-guard]); no tokens in messages; the envelope subject is never a name | None known | Mitigated |
| T-E7-4 | D | Poison messages block a consumer | Retries with cool-down, then dead-letter; `DeadLetterMonitor` gauge, Degraded health and runbook ([`dead-letter-replay.md`](../runbooks/dead-letter-replay.md)) | None known | Mitigated |

### E8 Device ingestion path

| ID | STRIDE | Threat | Mitigation and evidence | Residual risk | Status |
|---|---|---|---|---|---|
| T-E8-1 | S | A forged device feed | Client credentials of `carebridge-device-simulator` with the application role `ObservationsIngest` only; monitoring accepts machine tokens only from configured machine clients and only with application roles ([`ConfigureCareBridgeJwtBearer`][jwt]; [`MachineClientTests`][machine-tests]); the simulator runs locally only | A leaked simulator secret lets anyone post readings for any case until it is rotated | Mitigated |
| T-E8-2 | T | Implausible or malicious readings raise or hide alerts | Known LOINC code, exact UCUM unit, plausible range, at most 2 decimals, time window from 365 days ago to 5 minutes ahead ([`RecordObservationRequest`][obs-request]) | Plausible but false values are accepted (no device attestation) | Accepted (R10) |
| T-E8-3 | D | Flooding with readings | 1 to 500 readings a batch, `Idempotency-Key` required ([`RecordObservationBatchEndpoint`][obs-batch]); alert de-duplication | No per-client rate limit on the direct path (local only) | Mitigated |
| T-E8-4 | E | The demo reset's machine identity (#99) is misused: it writes cases, readings, alerts and tasks in three contexts and empties every context database | Client credentials of `carebridge-synthetic-data` with the application role `SyntheticData.Generate` only, trusted by care management, monitoring and coordination only, with no audit, insights or notification permission ([`ApplicationRolePermissions`][machine-tests]). The reset is manual only: a dashboard command with a confirmation locally, a manually triggered job in Azure. Its secret is a generated parameter locally and a Key Vault reference in Azure | Anyone who holds the secret, or can start the job, can replace the demo's data. That is acceptable for synthetic data (ADR-010) and would not be for real data | Accepted |

### E9 Audit chain

| ID | STRIDE | Threat | Mitigation and evidence | Residual risk | Status |
|---|---|---|---|---|---|
| T-E9-1 | T | Audit records changed or deleted | Locally the API's runtime login can only read and insert ([`AppendOnlyRolesMigrationStep`][append-only]; `RuntimeLogin_ChangingOrRemovingRecords_IsRefusedByTheDatabase`); every record carries a SHA-256 hash over its fields and the previous hash; `audit.verify` finds the first broken link ([`ChainVerifier`][chain-verifier]; [`TamperDetectionTests`][tamper-tests]) | Truncating the newest records is not detected without an external anchor; in Azure the API's identity is a PostgreSQL administrator, so only the chain detects changes | Accepted (R11) |
| T-E9-2 | R | Missing audit events | Every topic has an `audit` subscription; dead letters are monitored; access reads come from the BFF (T-E2-9) | Best-effort access events (R6) | Mitigated |
| T-E9-3 | I | Audit export used for formula injection in a spreadsheet | Cells starting with `= + - @`, tab or CR are prefixed with `'`, RFC 4180 quoting ([`AuditCsvTests`][csv-tests], #93) | None known | Mitigated |
| T-E9-4 | E | Non-auditors read or verify the trail | `audit.read` for OpsManager and Auditor, `audit.verify` and `audit.export` for Auditor only, matrix-tested | None known | Mitigated |

### E10 E-mail notifications

| ID | STRIDE | Threat | Mitigation and evidence | Residual risk | Status |
|---|---|---|---|---|---|
| T-E10-1 | I | PHI sent by e-mail | Templates carry case references and a link to the app, not clinical values ([`NotificationTemplates`][templates]) | E-mail is outside the app's control once sent | Mitigated |
| T-E10-2 | T | Header or template injection | Recipients from configuration only, parsed by MimeKit; templates are embedded and not user-editable | None known | Mitigated |

### E11 Build and release pipeline

| ID | STRIDE | Threat | Mitigation and evidence | Residual risk | Status |
|---|---|---|---|---|---|
| T-E11-1 | T | A compromised action or dependency | Actions pinned to commit SHAs; Dependabot with a cool-down; dependency review, CodeQL, Trivy (fs and images), gitleaks, Scorecard; SBOM and provenance attestations for images ([`workflows`][workflows]) | A malicious release that passes review | Mitigated |
| T-E11-2 | I | Secrets committed | gitleaks pre-commit and on every PR; GitHub push protection ([secret-scan-2026-12.md](secret-scan-2026-12.md)) | Historical findings are local development values, triaged | Mitigated |
| T-E11-3 | E | Workflow privilege abuse | Least-privilege `permissions`, `persist-credentials: false`, no `pull_request_target`; zizmor reports no finding in the workflows beyond the repository-wide `./.github/actions` style hint and one `github-env` write of a fixed path in the `prepare-e2e` action | A compromised maintainer account | Mitigated |

### E12 FHIR R4 facade: intake and read-only export

A second way in to case intake ([ADR-022](../decisions/022-fhir-r4-facade-with-the-firely-sdk.md), #114): the browser
posts a FHIR R4 `transaction` Bundle to `/fhir/r4/Bundle` (or `/fhir/r4`) on the BFF (DF13), which forwards it with a
care-management token (DF4); the facade parses it with the Firely SDK, checks the intake rules and runs the REST
intake's use case. And a second way out for care plans, tasks and readings (#115): `GET /fhir/r4/CarePlan`, `Task` and
`Observation`, by id or searched by the patient of a case, forwarded to care-management, coordination and monitoring
with each context's token, which map their REST reads' responses to R4. There is no machine client: the caller is a
signed-in user.

| ID | STRIDE | Threat | Mitigation and evidence | Residual risk | Status |
|---|---|---|---|---|---|
| T-E12-1 | S | Cross-site request forgery: another site makes the browser post a Bundle with the session | `/fhir` is an API path for the BFF: `X-CSRF: 1`, `SameSite=Strict`, `401` instead of a redirect ([`BffPaths.IsApiOrBff`][bff-paths]; `AFhirRequestWithoutTheCsrfHeader_Gets401_AndIsNotForwarded`, `AFhirRequestWithoutASession_Gets401_NotARedirect` in [`FhirRouteTests`][fhir-route-tests]) | None known | Mitigated |
| T-E12-2 | E | Intake or an export read without the right, or a FHIR path that bypasses the BFF's routing | `cases.write` on both intake endpoints, `cases.read` on the CapabilityStatement, and the REST read's permission on each exported type (`careplans.read`, `coordination.read`, `observations.read`), with rows in each context's `AuthorizationMatrixTests` ([care-management][matrix-tests], [coordination][fhir-coordination-matrix], [monitoring][fhir-monitoring-matrix]) and the outcomes in the `*FhirFacadeTests`; the API validates its token as on `/api` (T-E5-1); the BFF forwards only the paths in its table and answers `404` for any other `/fhir` path (`AFhirPathNoConfiguredContextClaims_Gets404ProblemDetails_NotTheSpa` in [`FhirRouteTests`][fhir-route-tests]; `/fhir/{**rest}` needs a session in [`EndpointAuthorizationTests`][bff-endpoint-tests]) | None known | Mitigated |
| T-E12-3 | T, D | Hostile FHIR input: malformed or deeply nested JSON, unknown elements, XML (entity expansion), oversized Bundles | JSON only (`415` for anything else, so no XML parser runs); a syntax check with `System.Text.Json` (depth limit 64), then the SDK's strict R4 deserializer (`400` with the element at fault); 1 MiB at the BFF and in the facade (`413`), at most 50 entries; the BFF's rate limit ([`FhirJson`][fhir-json]; [`FhirFacadeTests`][fhir-facade-tests], [`OperationOutcomesTests`][fhir-outcome-tests]) | Parsing a 1 MiB Bundle costs CPU on every request within the rate limit | Mitigated |
| T-E12-4 | T | A Bundle that is valid R4 but makes an inconsistent or wrong case: an unknown diagnosis, a future discharge, references to other resources, two primary diagnoses | The intake rules (`DischargeBundleReader`: transaction type, entries, references, a finished Encounter, one rank-1 diagnosis, ICD-10-CM codes from a curated value set), then the REST intake's domain rules and transaction (`OpenCaseHandler`); `422` or `409`, nothing stored ([`DischargeBundleReaderTests`][fhir-reader-tests]; `AnInvalidSample_IsRefused_AndStoresNothing` in [`FhirIntakeTests`][fhir-intake-tests]) | Clinically wrong but well-formed data, such as a plausible wrong diagnosis | Mitigated |
| T-E12-5 | I | Patient data in error responses or logs: an outcome that repeats submitted values, a Bundle written to the log | Diagnostics name elements but replace quoted values with `(value withheld)` (`OperationOutcomes.WithoutValues`, [`OperationOutcomesTests`][fhir-outcome-tests]); the export's `400` and `404` name the parameter, never the value or id sent (`TheIssues_DoNotEchoTheValuesSent` in [`FhirSearchTests`][fhir-search-tests]); the facade logs nothing of the Bundle; only the patient reference, primary diagnosis and discharge date are kept, and no FHIR resource is stored; `no-store` on the responses | None known | Mitigated |
| T-E12-6 | R | A user denies a FHIR intake | The same use case and integration events as `POST /api/v1/cases` (`Intake_PublishesTheSameEventsAsTheRestApi` in [`FhirIntakeTests`][fhir-intake-tests]), so Audit records it as T-E5-7 describes (E9) | As T-E5-7 | Partial (F1) |
| T-E12-7 | I | The export discloses more than the caller may see: patient data the REST API withholds from the same permission, or a patient identifier copied into contexts that do not hold one | Each export maps its REST read's own response (`CarePlanResponse`, `TaskResponse`, `ObservationResponse`) under the same permission; the patient is named only by the case id (`https://carebridge.example/fhir/sid/case`), never the patient reference, which needs `cases.read` (`ACasesPlan_IsReadAsAnR4CarePlan_OfThePatientOfTheCase_WithoutThePatientReference` in [`CarePlanFhirExportTests`][fhir-careplan-export-tests]); every exported resource validated as R4 ([`R4Validator`][fhir-validator]) | As the REST API: any holder of a permission reads every case's data of that kind (no per-case access control) | Mitigated |
| T-E12-8 | I, D | A search that returns more than was asked, or costs more than a page: an ignored filter, a list of cases, an unbounded page | The search takes exactly one case (`patient:identifier`, one value, the case system), `_count` 1 to 100 and the REST cursor; any other parameter, a second value or a comma list is a `400`, never ignored ([`FhirSearchTests`][fhir-search-tests]); the REST API's keyset pagination, a cursor scoped to its listing; the BFF's rate limit | None known | Mitigated |
| T-E12-9 | R | A user denies reading a patient's care plan, tasks or readings through FHIR | A search is a case-scoped read: the BFF publishes `PatientRecordAccessed` with the route key `/fhir/r4/{Type}?patient:identifier={caseId}` ([`AuditedReads`][fhir-audited-reads]; the FHIR rows of [`AccessAuditTests`][fhir-access-audit-tests]) | A read by id (`/fhir/r4/CarePlan/{id}`, `Task/{id}`, `Observation/{id}`) is not audited, as the REST reads of one item by its id are not: the BFF does not know its case. For a care plan this is weaker than REST, whose only read is under the case's path and audited. Best effort as R6 | Partial (R6) |

---

## 4. Top risks

The residual risks that matter most, highest first:

1. **R2, no per-case access model.** Every coordinator, clinician and operations manager can read every case. A real
   deployment needs care-team assignment (object-level authorization) or break-glass access with review. The access
   audit (#85) records who read which case, which makes misuse detectable but not impossible.
2. **R1, no multi-factor authentication** for the demo personas. In a real Entra External ID tenant, MFA belongs in the
   user flow or Conditional Access; the realm and the Entra script do not configure it.
3. **R11, audit chain without an external anchor**, and in Azure without database-level append-only protection. A
   database owner can truncate the newest records undetected.
4. **R3, broad database privileges in Azure** (each app's managed identity is a PostgreSQL Entra administrator).
5. **F1, failed authentication and authorization are not logged** by the context APIs (the 401/403 is returned, but no
   security event is written), which limits detection of probing.

---

## 5. Accepted risks

| ID | Risk | Why it is accepted | Revisit when |
|---|---|---|---|
| R1 | No MFA for personas (ASVS 6.3.3) | Synthetic demo accounts with generated passwords; MFA is an identity-provider setting (Entra Conditional Access / user flow) and not part of the reference | Any real users |
| R2 | No care-team (per-case) authorization | The product scope has no care-team model yet; reads of a case are audited (#85) | Before any non-synthetic data |
| R3 | One PostgreSQL server; per-app Entra administrators in Azure | Aspire 17 has no non-admin role API; follow-up recorded in [identity.md](../architecture/identity.md#follow-ups) | Per-database roles (#60 follow-up) |
| R4 | Integration events are not signed | Send rights are limited to the contexts' identities; signing adds key management for little gain inside one trust zone | A second publisher outside the system |
| R5 | `style-src 'unsafe-inline'` in the CSP (ZAP 10055) | Radix and Sonner set inline styles at run time; inline styles cannot run script, and no user content is rendered as CSS | The design system supports nonces or hashes |
| R6 | Access events (`PatientRecordAccessed`) are best effort | Reads are never refused for auditing; losses are counted and logged ([audit-log.md §7](../architecture/audit-log.md#delivery-and-its-limits)) | A durable outbox in the BFF |
| R7 | No WAF or DDoS protection | Not deployed; application-level limits only | A real deployment (Front Door / WAF) |
| R8 | Forwarded headers trusted from any proxy in Azure | Only the Container Apps ingress reaches the BFF | The BFF behind another proxy |
| R9 | Local Data Protection key ring not encrypted at rest | Local development database only; wrapped with Key Vault in Azure | — |
| R10 | Plausible but false device readings | No device attestation in a simulator-only feed | Real devices |
| R11 | Newest audit records can be truncated undetected; no append-only role in Azure | Anchoring needs a scheduled job, which the project does not run ([audit-log.md §5](../architecture/audit-log.md#5-what-the-chain-cannot-show-the-newest-records)) | Immutable anchor storage |
| R12 | ZAP Low/Informational findings listed in [section 7](#7-zap-baseline-scan) | Each is explained there | Next scan |
| R13 | One-click demo sign-in: in a local demo run anyone who reaches the BFF can sign in as any persona (T-E2-11) | It is the point of the demo (#100); synthetic personas and data only; the BFF serves `localhost`, allows it only in `Development` with Keycloak, and the Azure model cannot turn it on | Any shared or hosted demo, or real users |

## 6. Follow-ups (not fixed in #93)

| ID | Gap | Suggested fix |
|---|---|---|
| F1 | Context APIs do not log failed authentication (401) and authorization (403) as security events (ASVS 16.3.1, 16.3.2) | JwtBearer `OnAuthenticationFailed`/`OnChallenge`/`OnForbidden` events in `BuildingBlocks.Security` writing a structured warning (no token), with a test |
| F2 | No documented logging inventory, data classification or cryptographic inventory (ASVS 11.1, 14.1, 16.1) | One page under `docs/security/` |
| F3 | No "sign out everywhere" and no administrative session termination in the BFF (ASVS 7.4.5, 7.5.2) | Delete sessions by subject; Keycloak back-channel logout |
| F4 | Internal hop from the Container Apps ingress to the container is plain HTTP (ASVS 12.3.3) | Documented platform behaviour; end-to-end TLS would need certificates in every container |
| F5 | No documented remediation time frames for vulnerable dependencies (ASVS 15.1.1, 15.2.1) | Time frames per severity in `SECURITY.md`, matched to the Dependabot and Trivy gates |

---

## 7. ZAP baseline scan

**How:** [`.github/workflows/zap.yml`](../../.github/workflows/zap.yml) (manual dispatch, and pull requests that change
the scan or the BFF's security middleware) runs [`tests/e2e/scripts/zap-scan.ts`](../../tests/e2e/scripts/zap-scan.ts):
the AppHost with the production SPA build, a persona signed in through Keycloak, every screen and a demo case opened in
Chromium to record the SPA's own requests, then `zap-baseline.py` (spider and passive rules, no attacks) with the
session cookie and `X-CSRF: 1` added by [`.zap/hooks.py`](../../.zap/hooks.py). The gate fails on medium or higher
unless [`.zap/rules.tsv`](../../.zap/rules.tsv) accepts the rule with a reason, and when no `/api` call succeeded.

**Before the scan.** The passive rules were read against the BFF before the first run, and the cheap findings fixed
in #93: `Cross-Origin-Embedder-Policy: require-corp` (90004, Spectre isolation), `Cache-Control: no-store` on `/api`
and `/bff` responses that set no policy of their own (10015, 10049), a `charset` on every text file the SPA host serves
(90011), the `__Secure-` prefix on the OIDC correlation and nonce cookies, and HSTS for a year with subdomains.

**Local run, 2026-12-05** (ZAP 2.17.1 `stable`, persona Omar, production SPA build): 184 requests, 35 successful
`/api` calls (so the scan was authenticated), 65 passive rules passed, no High.

| Risk | Rule | Finding | Disposition |
|---|---|---|---|
| Medium | 10055-6 | CSP: `style-src 'unsafe-inline'` on the SPA's pages | Risk accepted (R5); IGNORE in `rules.tsv` |
| Low | 10035 | No `Strict-Transport-Security` | Local only: the AppHost runs the BFF in Development, where `UseHsts` is off so a localhost certificate never pins the browser. Outside Development the SPA and the proxied APIs send `max-age=31536000; includeSubDomains` (asserted by [`SpaHostingTests`][spa-tests]); IGNORE in `rules.tsv` |
| Info | 10024 | Authorization code in the callback URL | By design (`response_mode=query`, see [`BffAuthenticationExtensions`][bff-auth]): single use, PKCE-bound, redeemed by the BFF only, `Referrer-Policy: no-referrer`, the BFF redirects away at once; IGNORE in `rules.tsv` |
| Info | 10027 | "Suspicious" comment in `index.html` | The comment explains the theme script; no secret or internal detail |
| Info | 10015, 10049 | `no-store` on API responses, long `max-age` on hashed assets | Intended cache policy |
| Info | 10109 | Modern web application | Informational; the scan seeds the SPA's own requests for this reason |

The first run failed the gate on 10055-6 only. With the three IGNORE lines above in `rules.tsv`, the second run the
same day passed: no High, no unaccepted Medium, the same 35 successful `/api` calls. The requests ZAP reported under
`/api` with status 404 (15) or no response (status 0, 17) come from the spider, which requests paths the SPA never
calls (such as a context's version prefix without a resource).

---

## 8. Maintaining this model

- A new element, data flow, external dependency or trust boundary: add it to section 2 and its threats to section 3 in
  the same pull request.
- A threat marked mitigated needs evidence that a reviewer can open: a test, a configuration line or code.
- An accepted risk needs a reason and a trigger to revisit; a fixed follow-up moves to section 3 with its evidence.
- Run the ZAP workflow before a release and after any change to headers, cookies, the proxy or the SPA's hosting.

[spa]: ../../src/Frontend
[bff]: ../../src/Bff/CareBridge.Bff
[ticketstore]: ../../src/Bff/CareBridge.Bff/Sessions/DatabaseTicketStore.cs
[realm]: ../../infra/keycloak/carebridge-realm.json
[entra]: ../../infra/entra
[contexts]: ../../src/Contexts
[security-bb]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Security
[api-bb]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Api
[data-bb]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Data
[messaging-bb]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Messaging
[obs-batch]: ../../src/Contexts/Monitoring/Monitoring.Api/Features/RecordObservationBatch/RecordObservationBatchEndpoint.cs
[obs-request]: ../../src/Contexts/Monitoring/Monitoring.Api/Features/RecordObservation/RecordObservationRequest.cs
[simulator]: ../../tools/DeviceSimulator
[audit-chain]: ../../src/Contexts/Audit/Audit.Domain/Chain
[chain-verifier]: ../../src/Contexts/Audit/Audit.Domain/Chain/ChainVerifier.cs
[append-only]: ../../src/Contexts/Audit/Audit.Migrator/AppendOnlyRolesMigrationStep.cs
[templates]: ../../src/Contexts/Notifications/Notifications.Api/Infrastructure/Templates/NotificationTemplates.cs
[smtp]: ../../src/Contexts/Notifications/Notifications.Api/Infrastructure/Email/SmtpEmailSender.cs
[workflows]: ../../.github/workflows
[gitleaks]: ../../.github/workflows/gitleaks.yml
[csrf]: ../../src/Bff/CareBridge.Bff/Security/CsrfHeaderMiddleware.cs
[headers]: ../../src/Bff/CareBridge.Bff/Security/SecurityHeadersMiddleware.cs
[bff-auth]: ../../src/Bff/CareBridge.Bff/Authentication/BffAuthenticationExtensions.cs
[size-limit]: ../../src/Bff/CareBridge.Bff/Security/RequestSizeLimitMiddleware.cs
[rate-limit]: ../../src/Bff/CareBridge.Bff/Security/BffRateLimiting.cs
[spa-session]: ../../src/Frontend/src/shared/auth/session.ts
[spa-demo-session]: ../../src/Frontend/src/shared/demo/demo-session.ts
[demo-agent]: ../../src/Bff/CareBridge.Bff/Demo/DemoLoginAgent.cs
[bff-hosting]: ../../src/AppHost/CareBridge.Hosting/CareBridgeBffHostingExtensions.cs
[jwt]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Security/Authentication/ConfigureCareBridgeJwtBearer.cs
[role-permissions]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Security/RolePermissions.cs
[identity-hosting]: ../../src/AppHost/CareBridge.Hosting/CareBridgeIdentityHostingExtensions.cs
[idempotency]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Api/Idempotency/IdempotencyMiddleware.cs
[if-match]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Api/Concurrency/ConditionalRequestEndpointExtensions.cs
[npgsql-auth]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Data/Entra/CareBridgeNpgsqlAuthentication.cs
[messaging]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Messaging/CareBridgeMessagingExtensions.cs
[csrf-tests]: ../../tests/Bff.Tests/CsrfTests.cs
[spa-tests]: ../../tests/Bff.Tests/SpaHostingTests.cs
[session-tests]: ../../tests/Bff.Tests/SessionTests.cs
[demo-tests]: ../../tests/Bff.Tests/DemoSignInTests.cs
[bff-keycloak-tests]: ../../tests/Bff.Integration.Tests/BffKeycloakTests.cs
[apphost-bff-tests]: ../../tests/CareBridge.AppHost.Tests/AppHostBffModelTests.cs
[apphost-publish-tests]: ../../tests/CareBridge.AppHost.Tests/AppHostAzurePublishTests.cs
[proxy-tests]: ../../tests/Bff.Tests/ProxyTests.cs
[bff-endpoint-tests]: ../../tests/Bff.Tests/EndpointAuthorizationTests.cs
[livehub-tests]: ../../tests/Bff.Tests/LiveHubTests.cs
[rate-tests]: ../../tests/Bff.Tests/RateLimitTests.cs
[ticket-tests]: ../../tests/Bff.Tests/TicketStoreTests.cs
[refresh-tests]: ../../tests/Bff.Tests/TokenRefreshTests.cs
[realm-tests]: ../../tests/Identity.Integration.Tests/KeycloakRealmTests.cs
[zerotrust-tests]: ../../tests/BuildingBlocks.Security.Tests/ZeroTrustServiceTests.cs
[entra-tests]: ../../tests/BuildingBlocks.Security.Tests/EntraExternalIdTokenTests.cs
[machine-tests]: ../../tests/BuildingBlocks.Security.Tests/MachineClientTests.cs
[security-startup-tests]: ../../tests/BuildingBlocks.Security.Tests/StartupTests.cs
[matrix-tests]: ../../tests/CareManagement.Api.Tests/Security/AuthorizationMatrixTests.cs
[arch-tests]: ../../tests/Architecture.Tests
[inbox-tests]: ../../tests/BuildingBlocks.Messaging.Tests/InboxTests.cs
[phi-guard]: ../../tests/Contracts.Tests/Phi/PhiGuard.cs
[tamper-tests]: ../../tests/Audit.Integration.Tests/Chain/TamperDetectionTests.cs
[csv-tests]: ../../tests/Audit.Api.Tests/Features/AuditCsvTests.cs
[bff-paths]: ../../src/Bff/CareBridge.Bff/BffPaths.cs
[fhir-routes]: ../../src/Bff/CareBridge.Bff/Proxy/FhirRoutes.cs
[fhir-facade]: ../../src/Contexts/CareManagement/CareManagement.Api/Features/Fhir
[fhir-intake]: ../../src/Contexts/CareManagement/CareManagement.Api/Features/FhirIntake
[fhir-json]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Fhir/FhirJson.cs
[fhir-block]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Fhir
[fhir-search-tests]: ../../tests/BuildingBlocks.Fhir.Tests/FhirSearchTests.cs
[fhir-validator]: ../../tests/BuildingBlocks.Fhir.Tests/Validation/R4Validator.cs
[fhir-careplan-export-tests]: ../../tests/CareManagement.Api.Tests/Fhir/CarePlanFhirExportTests.cs
[fhir-coordination-matrix]: ../../tests/Coordination.Api.Tests/Security/AuthorizationMatrixTests.cs
[fhir-monitoring-matrix]: ../../tests/Monitoring.Api.Tests/Security/AuthorizationMatrixTests.cs
[fhir-audited-reads]: ../../src/Bff/CareBridge.Bff/AccessAudit/AuditedReads.cs
[fhir-access-audit-tests]: ../../tests/Bff.Tests/AccessAuditTests.cs
[fhir-route-tests]: ../../tests/Bff.Tests/FhirRouteTests.cs
[fhir-facade-tests]: ../../tests/CareManagement.Api.Tests/Fhir/FhirFacadeTests.cs
[fhir-outcome-tests]: ../../tests/BuildingBlocks.Fhir.Tests/OperationOutcomesTests.cs
[fhir-reader-tests]: ../../tests/CareManagement.Api.Tests/Fhir/DischargeBundleReaderTests.cs
[fhir-intake-tests]: ../../tests/CareManagement.Api.Tests/Fhir/FhirIntakeTests.cs
