# Security and Compliance

**Document type:** Security architecture
**Status:** Living document
**Last updated:** 2026-12-05

This project is **HIPAA-aware by design**, uses **synthetic data only**, and is **not a certified production healthcare platform**. This document describes the security architecture honestly — what is implemented, what is designed for, and what is explicitly out of scope.

The security case for v2 (#93) is in three documents: the [STRIDE threat model](../security/threat-model.md) (data
flows, trust boundaries, threats with evidence, accepted risks), the [OWASP ASVS 5.0 Level 2 checklist](../security/asvs-l2.md)
and the authenticated [ZAP baseline scan](../security/threat-model.md#7-zap-baseline-scan) (`.github/workflows/zap.yml`).
Where this page and the threat model differ, the threat model is current.

---

## Security Principles

1. **Defense in depth.** Multiple security layers — identity, network, encryption, audit — so no single failure exposes the system.
2. **Least privilege.** Every identity (user or service) gets only the access it needs. No shared admin accounts, no wildcard RBAC.
3. **Zero static secrets.** No passwords, connection strings or keys in tracked files. Locally they are generated Aspire parameters kept in the AppHost's user secrets; in the Azure templates the apps use managed identities, and the BFF's one secret is a Key Vault reference.
4. **Audit everything.** Every state change is recorded with who, what, when, and why. The audit trail is immutable.
5. **Synthetic data only.** No real PHI enters the system. But the architecture applies PHI-protective patterns so the design is transferable to real-world scenarios.
6. **Assume breach, design defensively.** Network segmentation, encrypted channels, and scoped identities limit blast radius if any component is compromised.

---

## Identity Model

v2 follows [ADR-018](../decisions/018-identity-oidc-bff.md): an OIDC Backend-for-Frontend, Keycloak locally,
Microsoft Entra External ID in Azure, and zero-trust services. The legacy v0.6 services and their identity model were
deleted at the cutovers, the last at #89; this section describes v2.

```mermaid
graph LR
    subgraph User Authentication
        USER[User Browser] -->|Session cookie| BFF[BFF]
        BFF -->|OIDC code flow + PKCE| IDP[Keycloak locally<br/>Entra External ID in Azure]
    end

    subgraph Service Authentication in the Azure templates
        APP[Container app] -->|Managed identity| ENTRA[Microsoft Entra ID]
        ENTRA -->|Token, Azure RBAC| AZURE[PostgreSQL / Service Bus /<br/>Key Vault / Communication Services]
    end

    BFF -->|Bearer JWT, one audience per context| BACKEND[Context APIs<br/>validate every token]
```

### Workforce Identity
- Users sign in to the **BFF** with OAuth 2.0 / OIDC (authorization code flow with PKCE). The browser holds only a
  session cookie, never a token (#49; [the BFF section below](#the-bff-session-csrf-and-browser-hardening)).
- The identity provider issues **roles** (`roles` claim). Permissions exist only in code.
- For each downstream context the BFF obtains a separate access token for that context's audience
  (`carebridge-<context>`): Keycloak token exchange locally, the target API's scope in Entra. A token stolen from one
  context cannot be replayed against another.

### The BFF: session, CSRF and browser hardening

Implemented in #49 (`src/Bff/CareBridge.Bff`, [README](../../src/Bff/CareBridge.Bff/README.md)):

- **Confidential OIDC client.** Authorization code flow with PKCE `S256` (pushed authorization requests where the
  provider offers them, as Keycloak does), client secret from an Aspire parameter or Key Vault, scopes `openid` and
  `profile`. The SPA never sees the client secret, an ID token, an access token or a refresh token; `GET /bff/user`
  returns `sub`, `name`, roles and the role's permissions only.
- **Server-side session.** The cookie `__Host-carebridge-session` (`HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/`,
  no `Domain`, no expiry) carries only an opaque key. The sign-in's correlation and nonce cookies are `__Secure-`
  prefixed (#93). The ticket, with the tokens, is encrypted with ASP.NET Core Data
  Protection and stored in the BFF's PostgreSQL database under the SHA-256 of that key, so a database dump alone gives
  neither a usable cookie nor the tokens. The key ring lives in the same database. Idle timeout 30 minutes (sliding),
  absolute lifetime 8 hours; the access token is refreshed shortly before it expires, and a refused refresh ends the
  session.
- **Logout** (`POST /bff/logout`) deletes the session, revokes the refresh token and ends the session at the identity
  provider (RP-initiated logout, `id_token_hint` kept server-side behind a single-use handle).
- **One token per context.** For `/api/{context}/...` and the FHIR paths under `/fhir/r4` the BFF exchanges the session's access token for one with the
  context's audience (RFC 8693, sending `scope` and `audience`), caches it per session and audience until shortly
  before it expires, and forwards the request with `Authorization: Bearer`. The browser's `Cookie`, `Authorization`
  and `X-CSRF` headers never reach a service; `Set-Cookie` from a service never reaches the browser.
- **CSRF.** Besides `SameSite=Strict`, every request to `/api`, `/fhir` and `/bff` must carry `X-CSRF: 1`, which a cross-site
  form or image cannot send and a cross-site `fetch` cannot send without a CORS preflight the BFF never grants. Only the
  top-level navigations (`/bff/login`, the end-session redirect) and the OIDC callbacks are exempt. A missing header is
  `401` (ADR-018 §1).
- **API calls never redirect.** An unauthenticated or expired call to `/api`, `/fhir` or `/bff` gets `401` ProblemDetails; only
  page navigations are redirected to the sign-in.
- **Security headers** on every response: a strict Content Security Policy (`default-src 'self'`, no inline script or
  style, `frame-ancestors 'none'`, `object-src 'none'`, `base-uri 'none'`), `X-Content-Type-Options: nosniff`,
  `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, a restrictive `Permissions-Policy`,
  `Cross-Origin-Opener-Policy` and `Cross-Origin-Resource-Policy: same-origin`, `Cross-Origin-Embedder-Policy:
  require-corp`, `Cache-Control: no-store` on `/api`, `/fhir` and `/bff` responses, and HSTS for a year with subdomains outside
  Development (the last three since #93). While
  the BFF proxies the Vite dev server (local only), the CSP allows the inline script and styles that HMR needs.
- **Abuse limits.** Request bodies over 1 MiB are refused (`413`). A fixed-window rate limit per user (`sub`, or the
  IP address before sign-in) of 300 requests a minute on `/api`, `/fhir` and `/bff` answers `429` ProblemDetails with
  `Retry-After`.
- **Deny by default.** The BFF's fallback policy requires a session. Anonymous endpoints are an explicit allow-list
  (health probes, `/bff/login`, `/bff/logout`, the end-session redirect, the SPA's static files and, when the demo sign-in is on, `/bff/demo/personas` and
  `/bff/demo/sign-in`), checked by a test
  with the security building block's `EndpointAuthorizationAudit`. The BFF checks no permission itself: each context
  does, from the token.
- **Demo sign-in (#100), local demo runs only.** `POST /bff/demo/sign-in` (with `X-CSRF`) runs the same authorization
  code flow as `/bff/login` and fills in Keycloak's login form with the persona's generated password on the server; no
  password or token reaches the browser, and direct access grants stay off. Off by default; the BFF refuses to start
  with it outside `Development` or with Entra External ID. Anyone who reaches a local demo BFF can act as any persona
  (accepted risk R13 in the [threat model](../security/threat-model.md)).
- **No legacy routes.** The legacy gateway and its mock user (finding F2) were deleted at the last cutover (#89); the
  BFF routes only to the v2 contexts.

### Service Identity

- **Locally** the services connect to PostgreSQL, the Service Bus emulator and Keycloak with connection strings and
  passwords the AppHost generates as secret Aspire parameters (`GenerateParameterDefault`, persisted in its user
  secrets); nothing is committed.
- **In the Azure templates** each container app has its own user-assigned managed identity (`AZURE_CLIENT_ID`).
  PostgreSQL accepts Microsoft Entra authentication only, Service Bus has local (SAS) authentication disabled, and the
  roles are scoped: Data Sender and Data Receiver on Service Bus for the context APIs; Key Vault Secrets User and Crypto
  Service Encryption User for the BFF ([Azure landing zone, security notes](../deployment/azure.md#security-notes)).
  An app's identity is still a PostgreSQL Entra administrator, as Aspire generates it; narrowing it to per-database
  roles is a follow-up of #60.
- The device simulator, a non-user caller, signs in with the client credentials grant and the application role
  `Observations.Ingest` (ADR-018 §3); it runs locally only.

---

## Authorization: Roles and Permissions

The persona → role → permission matrix is defined in [ADR-018 §4](../decisions/018-identity-oidc-bff.md#4-persona--role--permission-matrix)
and is the single source of truth. It replaces the legacy v0.6 matrix (CareCoordinator, Clinician, OperationsManager,
PlatformAdmin) that this document used to describe: the roles are `CareCoordinator`, `Clinician`, `OpsManager` and
`Auditor`, `PlatformAdmin` is dropped as an application role, and least privilege is tightened. The ADR lists the
deviations.

### Enforcement (implemented in #50)
- **Every context validates the JWT itself.** `CareBridge.BuildingBlocks.Security` (`AddCareBridgeSecurity`) checks the
  RS256 signature against the authority's keys, the issuer, the lifetime, the context's own audience and that `azp` is
  the BFF. A service does not start without its authority, audience and authorized party.
- **Deny by default.** The fallback policy requires an authenticated user. Every endpoint declares exactly one
  permission (`RequirePermission(Permissions.Cases.Write)`), satisfied by the roles that grant it in `RolePermissions`,
  the ADR matrix in code. Only the health probes are anonymous.
- **The actor comes only from the token.** `ICurrentActor` reads `sub` from the validated principal; audit columns and
  events use it. Request bodies never carry an actor.
- **Resource-based checks** (for example "only the assignee completes a task") may narrow access inside a handler, never
  widen it.
- **Tested on every PR.** Each context's authorization-matrix tests run every persona against every endpoint with real
  tokens and the real JwtBearer handler, check anonymous and invalid-token requests, and fail when an endpoint has no
  matrix entry or permission. A test parses the ADR table and compares it with `RolePermissions`.

How to use it: [docs/developer/security.md](../developer/security.md).

---

## Service Authentication and Authorization

### Internal Service Communication
- **Only the BFF is reachable from outside.** In the Azure templates the BFF has the only external ingress; the six
  context APIs have internal ingress in the Container Apps environment. Locally every process listens on localhost.
- **The network location of a caller is never trusted.** Synchronous calls are BFF → context only, each with a bearer
  token for that context's audience, validated by the context. There is no trusted user-context header.
- No context calls another context's API (`Context_MakesNoSynchronousCalls` in `tests/Architecture.Tests`). The one
  non-user caller, the device simulator, uses its own client-credentials token (above).
- **No service mesh mTLS** — an explicit trade-off. Tokens authenticate every request. The hop from the Container Apps
  ingress to a container is plain HTTP inside the environment (threat model, finding F4).

### Service Bus Messages
- Messages carry the CloudEvents type, source and time and the W3C `traceparent`, **not user tokens**. Payloads carry
  identifiers and codes, no PHI; the contract tests' PHI guard checks every event.
- Event consumers process messages under the service's own identity, not a user identity.
- An action triggered by an event (a task created from an alert) is published as its own event and audited like any
  other, linked to the triggering trace by its `traceId`; the audit record names a user only when the event does
  ([audit log §1](audit-log.md#1-what-is-recorded)).

---

## Secret Management

### What Secrets Exist

| Secret | Locally (`aspire run`) | In the Azure templates |
|---|---|---|
| PostgreSQL credentials | Generated Aspire parameter (server password; the audit API's append-only login) | None: Entra authentication with each app's managed identity |
| Service Bus credentials | The emulator's connection string, generated by the AppHost | None: managed identity and RBAC; SAS keys disabled |
| BFF OIDC client secret | Generated Aspire parameter, imported into the Keycloak realm | Key Vault secret, referenced by the container app (a Key Vault reference) |
| Keycloak persona passwords and client secrets | Generated Aspire parameters | Not applicable: Entra External ID holds the users ([`infra/entra`](../../infra/entra/README.md)) |
| BFF Data Protection key ring (encrypts the sessions) | In the BFF's database | In the BFF's database, wrapped with a Key Vault key |
| E-mail provider | Mailpit, no credentials | Azure Communication Services with the notifications API's managed identity |

### Access Pattern
- The AppHost passes secrets to the processes as environment variables at start-up; no secret is in an
  `appsettings*.json` file, a test fixture or the generated Bicep (CLAUDE.md, the secret scan in
  [`docs/security`](../security/secret-scan-2026-12.md)).
- In Azure the only secret is the BFF's client secret, which the container app reads through its managed identity as
  a Key Vault reference; rotating it in Key Vault and restarting the revision picks up the new value.

### What Is NOT a Secret
- Topic and subscription names, audiences, authority URLs, client ids (configuration)
- Routing rules, care-plan templates and monitoring rules (configuration files and embedded JSON)
- Log levels (`appsettings.json`)

---

## Encryption in Transit and at Rest

| Layer | Locally (`aspire run`) | In the Azure templates |
|---|---|---|
| Browser → BFF | HTTPS with the .NET development certificate (`https://localhost:7100`) | TLS at the Container Apps ingress; HSTS |
| BFF → context APIs | Local HTTP or HTTPS (service discovery `https+http://`) | Internal ingress; the hop from the ingress to the container is plain HTTP (threat model F4) |
| Services → PostgreSQL | Container on the local Docker network | TLS required (`sslmode=require`) |
| Services → Service Bus | Emulator on the local Docker network | AMQP over TLS |
| Services → Key Vault, Communication Services, Azure Monitor | Not used | HTTPS |
| PostgreSQL at rest | Docker volume, unencrypted (synthetic data only) | Flexible Server storage encryption, enabled by default |
| Service Bus at rest | Not applicable | Encrypted by default |
| Sessions in the BFF's database | Encrypted with ASP.NET Core Data Protection | The same, with the key ring wrapped by Key Vault |

---

## Audit Logging

The v2 audit log is built (#84): [audit-log.md](audit-log.md) describes what it records, how it is append-only and
how its hash chain is verified. The sections below summarize it; where they differ, audit-log.md is current.

### What Gets Audited

The audit context records **every integration event** of every context, 21 event types today (the generated
[event catalog](api-and-event-contracts.md#event-catalog)), one record per event:

- Case opened and status changes; care plan activated; milestones completed, skipped and missed
- Observations recorded
- Alerts raised, acknowledged, resolved and escalated
- Tasks created, assigned, changed and completed
- Appointments booked, changed, completed and missed
- Notifications sent
- Reads of a patient's record, reported by the BFF (below)

Not audited: sign-in and sign-out (the identity provider's own logs), failed e-mail deliveries (a notification's
status in the notifications context) and configuration changes (configuration is files under version control).

### Reads of Patient Records (Access Auditing)

Reads change nothing, so no context publishes an event for them; the BFF reports them (#85, audit-log.md section 7).
After it has proxied a case-scoped read that the API answered with `2xx` (the case, its care plan, observations,
alerts, tasks, appointments or timeline, and a FHIR search of a case's care plans, tasks or observations), it publishes `PatientRecordAccessed`: the reader's user id, the case id, the
route template (never the URL as sent) and a purpose code from the role (`treatment`, `operations`, `unspecified`).
No names, no e-mail addresses, no clinical values.

- **Aggregated:** one record per user and case per 5 minutes (`Bff:AccessAudit:Window`), so a case page's dozen reads
  are one access, not a dozen records.
- **Not audited:** lists without a case (the case list, the work queue, the alert queue: many patients' summaries at
  once, not audited per item), reads of one item by its own id (including the FHIR reads `CarePlan/{id}`, `Task/{id}`
  and `Observation/{id}`), the audit API itself, and writes (audited by the contexts' events). Denied, missing and failed reads are not accesses.
- **Best-effort:** the BFF has no outbox; events queued in its memory are lost if it crashes, and dropped (counted and
  logged) when Service Bus has been down long enough to fill the queue. The read is never refused for it.
- A test checks the audited routes against the OpenAPI contracts, so a new case-scoped read cannot go unaudited
  silently.

### Audit Record Structure

The fields of an audit record, and where each comes from, are in [audit log §1](audit-log.md#1-what-is-recorded):
the event's id, type, version and source, the subject and the case, the acting user's id when the event names one,
the trace id, the event's JSON payload and the chain fields. No names or e-mail addresses: the events carry none.

### Audit Integrity
- Audit records are **append-only** in PostgreSQL: the audit API's database login can read and insert them, and
  nothing else (locally; in Azure the API's identity is still a PostgreSQL administrator, audit-log.md section 2).
- Every record carries the SHA-256 hash of its fields and of the previous record (a hash chain). `audit.verify`
  (Compliance Auditor) recomputes it and points at the first broken link, which shows a change made with the owner's
  rights. The newest records need an anchor kept outside the database (audit-log.md, section 5).
- Audit read APIs are **read-only**. No endpoints modify audit data.
- Missing audit events (DLQ) are treated as high-priority operational issues.

---

## Sensitive Data Handling

### Synthetic Data Design
All patient data is generated by the synthetic data generator. No real clinical data, no real patient identifiers, no real addresses or phone numbers.

### PHI-Protective Patterns (Applied Even with Synthetic Data)
These patterns are implemented to demonstrate healthcare-aware design:

- **No contact data:** the v2 model holds a synthetic patient reference and no names or contact details, so there is no field-level filtering by role (ASVS 8.1.2 is N/A in the [checklist](../security/asvs-l2.md)).
- **Telemetry without PHI:** logs, span attributes and metric tags carry ids, codes and types, never reading values or free text ([developer guide §5](../developer/observability.md#5-phi-rules-for-telemetry)).
- **Events without PHI:** integration events carry identifiers and codes; the contract tests' PHI guard checks every event.
- **Pushes and notifications without PHI:** a live push carries ids, the change and the severity; a notification says that something happened to a case and links to the SPA.
- **Audit payloads:** the events' own payloads, so the same rule holds.

---

## Synthetic Data Policy

- All patient data is **generated**, not sourced from any real dataset ([ADR-010](../decisions/010-synthetic-data-only.md)).
- The demo caseload is seeded by the care-management and monitoring migrators, and live readings come from the device
  simulator (`tools/DeviceSimulator`), all with the fixed synthetic ids listed in [demo data](../developer/demo-data.md).
- Intake takes a patient reference of the form `PT-` and 6 to 10 digits, a synthetic surrogate, and no name, birth
  date or contact detail; there is no import of real patient data.
- The README and the documentation state the synthetic-data-only policy explicitly.

---

## Logging Hygiene

### Structured Logging Format

Every process logs through `ILogger` and the OpenTelemetry logging provider (no Serilog, ADR-015): each record carries
the formatted message, its structured fields and scopes as attributes, and the trace and span id of the span it was
written in, so a log line links to its trace ([developer guide](../developer/observability.md)).

### What Is NOT Logged
- Patient names, addresses, phone numbers
- MRN or patient identifiers beyond synthetic case IDs
- Observation values (vital sign readings)
- JWT token contents
- Connection strings or secrets
- Full request/response bodies for APIs handling patient data

### Log Levels

| Level | When Used | Production |
|---|---|---|
| Debug | Detailed diagnostic info | Disabled |
| Information | Normal operational events | Enabled |
| Warning | Degraded conditions, retries, approaching limits | Enabled |
| Error | Failures requiring attention | Enabled |
| Critical | System-level failures | Enabled |

---

## Threat Boundaries

The trust boundaries of the running system and the data flows across them are in the
[STRIDE threat model](../security/threat-model.md); this is the summary for the Azure templates.

```mermaid
graph TB
    subgraph Internet[Untrusted: Internet]
        USER[User Browser]
        ATTACKER[Potential Attacker]
    end

    subgraph Env[Container Apps environment]
        BFF[BFF: the only external ingress]
        SERVICES[Six context APIs: internal ingress]
    end

    subgraph Data[Azure PaaS: identity-based access]
        PG[(PostgreSQL Flexible Server)]
        SB[Service Bus]
        KV[Key Vault]
    end

    subgraph Control[Control Plane: CI/CD]
        GHA[GitHub Actions]
        AZ[Azure Resource Manager]
    end

    USER -->|HTTPS, session cookie| BFF
    ATTACKER -.->|no session, no token| BFF
    BFF -->|Bearer token per audience| SERVICES
    SERVICES --> PG & SB
    BFF --> PG & SB & KV
    GHA -.->|OIDC, inert: never run by this project| AZ
```

| Boundary | Trust Level | Protection |
|---|---|---|
| Internet → BFF | Untrusted | TLS, session cookie with `X-CSRF`, security headers, request-size and rate limits |
| BFF → context APIs | Untrusted (zero trust) | Bearer JWT per context audience, validated by every service; permission policies, deny by default; internal ingress only |
| Services → Azure PaaS | Identity-based | Managed identities and RBAC; PostgreSQL Entra-only, Service Bus without SAS; public endpoints (no private endpoints, [Azure security notes](../deployment/azure.md#security-notes)) |
| GitHub Actions → Azure | Controlled (CI/CD) | OIDC federation, no stored credentials; the deploy workflow is inert in this repository |

---

## Abuse and Misuse Considerations

| Vector | Mitigation |
|---|---|
| Brute-force authentication | The identity provider: Keycloak's brute-force detection and password policy locally (#93), Entra External ID's smart lockout in Azure. The BFF holds no user passwords, except the synthetic personas' generated passwords in a local demo run with the one-click sign-in on (#100; never in Azure). |
| API abuse / high request rate | The BFF limits each user (or IP before sign-in) to 300 requests a minute on `/api`, `/fhir` and `/bff` and refuses bodies over 1 MiB. |
| Cross-site request forgery | `SameSite=Strict` session cookie plus the `X-CSRF: 1` header on every `/api`, `/fhir` and `/bff` request (#49, #114). |
| Malformed observation data | Validation of every field and of each type's unit and plausible range; invalid payloads rejected with 400 ProblemDetails. |
| Notification spam | At most one notification per event, recipient and channel (a unique index); routing rules decide who gets what; e-mail only for High and Critical alerts and escalations. |
| Direct backend service access | The context APIs have internal ingress only in the Azure templates. A direct call still needs a valid token for the context's audience. |
| SQL injection | EF Core parameterized queries. No raw SQL from user input. |
| XSS | React auto-escapes output. The BFF's strict CSP allows no inline or third-party script, and no token is reachable from JavaScript. |
| Unauthorized data access | Permission policies in every service, deny by default, authorization-matrix tests on every PR. |

---

## Healthcare-Specific Compliance Posture

### What This Project Demonstrates
- **HIPAA-aware design patterns:** audit trail, access control, encryption, minimum necessary principle, logging hygiene.
- **Standard codes:** observations are LOINC-coded and diagnoses ICD-10-CM. A FHIR R4 facade accepts a discharge Bundle at `/fhir/r4` ([ADR-022](../decisions/022-fhir-r4-facade-with-the-firely-sdk.md)): strict R4 parsing, a curated ICD-10-CM value set, `OperationOutcome` errors that never echo submitted values, and the same permission (`cases.write`) and BFF session as the REST intake. It stores no FHIR resource. Care plans,
  tasks and readings can be read back as R4 `CarePlan`, `Task` and `Observation` resources (#115): the REST reads'
  data under their permissions, the patient named only by the case id, searches audited as case reads. SMART on FHIR
  scopes are not supported.
- **Azure security practices in the templates:** managed identities with scoped RBAC, Entra-only PostgreSQL, Service Bus without SAS keys, Key Vault references.
- **NIST 800-66 awareness:** security controls informed by the HIPAA Security Rule implementation guide.

### What This Project Does NOT Claim
- **HIPAA certification** — HIPAA does not have a "certification." Compliance is assessed per covered entity.
- **BAA coverage** — No Business Associate Agreement is needed because no real PHI is processed.
- **SOC 2 compliance** — No formal audit has been conducted.
- **Penetration test results** — No formal pen test has been performed.
- **Production healthcare readiness** — This is a reference implementation using synthetic data.

### Honest Framing
This project shows that the architect understands healthcare security requirements and can design systems that respect them. It does not pretend to be a compliant production system. The gap between this reference implementation and a production-certified system is primarily operational (BAA, formal audits, incident response SLAs, staff training) rather than architectural.

---

## Threat Model

The v0.6 threat table that stood here (AKS, FHIR, Cosmos DB) is replaced by the v2
[STRIDE threat model](../security/threat-model.md) (#93): every element of the running system, its threats with the
mitigations and the evidence for them, the residual risks, the accepted risks and the follow-ups. The
[ASVS 5.0 Level 2 checklist](../security/asvs-l2.md) assesses the requirements one by one.
