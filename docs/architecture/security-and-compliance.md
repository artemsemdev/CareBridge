# Security and Compliance

**Document type:** Security architecture
**Status:** Living document
**Last updated:** 2026-12-02

This project is **HIPAA-aware by design**, uses **synthetic data only**, and is **not a certified production healthcare platform**. This document describes the security architecture honestly — what is implemented, what is designed for, and what is explicitly out of scope.

---

## Security Principles

1. **Defense in depth.** Multiple security layers — identity, network, encryption, audit — so no single failure exposes the system.
2. **Least privilege.** Every identity (user or service) gets only the access it needs. No shared admin accounts, no wildcard RBAC.
3. **Zero static secrets.** No passwords, connection strings, or API keys in source code, environment files, or Kubernetes manifests. Everything flows through Key Vault and Workload Identity.
4. **Audit everything.** Every state change is recorded with who, what, when, and why. The audit trail is immutable.
5. **Synthetic data only.** No real PHI enters the system. But the architecture applies PHI-protective patterns so the design is transferable to real-world scenarios.
6. **Assume breach, design defensively.** Network segmentation, encrypted channels, and scoped identities limit blast radius if any component is compromised.

---

## Identity Model

v2 follows [ADR-018](../decisions/018-identity-oidc-bff.md): an OIDC Backend-for-Frontend, Keycloak locally,
Microsoft Entra External ID in Azure, and zero-trust services. The legacy v0.6 services keep their current model until
the M2 BFF cutover deletes it; this section describes v2.

```mermaid
graph LR
    subgraph User Authentication
        USER[User Browser] -->|Session cookie| BFF[BFF]
        BFF -->|OIDC code flow + PKCE| IDP[Keycloak locally<br/>Entra External ID in Azure]
    end

    subgraph Service Authentication
        POD[Service Pod] -->|Federated token| WI[Workload Identity]
        WI -->|Azure RBAC| AZURE[Azure Resources<br/>PostgreSQL / SB / KV]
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
  no `Domain`, no expiry) carries only an opaque key. The ticket, with the tokens, is encrypted with ASP.NET Core Data
  Protection and stored in the BFF's PostgreSQL database under the SHA-256 of that key, so a database dump alone gives
  neither a usable cookie nor the tokens. The key ring lives in the same database. Idle timeout 30 minutes (sliding),
  absolute lifetime 8 hours; the access token is refreshed shortly before it expires, and a refused refresh ends the
  session.
- **Logout** (`POST /bff/logout`) deletes the session, revokes the refresh token and ends the session at the identity
  provider (RP-initiated logout, `id_token_hint` kept server-side behind a single-use handle).
- **One token per context.** For `/api/{context}/...` the BFF exchanges the session's access token for one with the
  context's audience (RFC 8693, sending `scope` and `audience`), caches it per session and audience until shortly
  before it expires, and forwards the request with `Authorization: Bearer`. The browser's `Cookie`, `Authorization`
  and `X-CSRF` headers never reach a service; `Set-Cookie` from a service never reaches the browser.
- **CSRF.** Besides `SameSite=Strict`, every request to `/api` and `/bff` must carry `X-CSRF: 1`, which a cross-site
  form or image cannot send and a cross-site `fetch` cannot send without a CORS preflight the BFF never grants. Only the
  top-level navigations (`/bff/login`, the end-session redirect) and the OIDC callbacks are exempt. A missing header is
  `401` (ADR-018 §1).
- **API calls never redirect.** An unauthenticated or expired call to `/api` or `/bff` gets `401` ProblemDetails; only
  page navigations are redirected to the sign-in.
- **Security headers** on every response: a strict Content Security Policy (`default-src 'self'`, no inline script or
  style, `frame-ancestors 'none'`, `object-src 'none'`, `base-uri 'none'`), `X-Content-Type-Options: nosniff`,
  `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, a restrictive `Permissions-Policy`,
  `Cross-Origin-Opener-Policy` and `Cross-Origin-Resource-Policy: same-origin`, and HSTS outside Development. While
  the BFF proxies the Vite dev server (local only), the CSP allows the inline script and styles that HMR needs.
- **Abuse limits.** Request bodies over 1 MiB are refused (`413`). A fixed-window rate limit per user (`sub`, or the
  IP address before sign-in) of 300 requests a minute on `/api` and `/bff` answers `429` ProblemDetails with
  `Retry-After`.
- **Deny by default.** The BFF's fallback policy requires a session. Anonymous endpoints are an explicit allow-list
  (health probes, `/bff/login`, `/bff/logout`, the end-session redirect and the SPA's static files), checked by a test
  with the security building block's `EndpointAuthorizationAudit`. The BFF checks no permission itself: each context
  does, from the token.
- **The legacy stack** stays behind the BFF until its cutovers: the legacy API paths are routed to the legacy gateway
  for signed-in users, with no token and no user header, and the gateway's mock user (finding F2) is switched off.

### Service Identity
- Each service pod authenticates to Azure resources via **AKS Workload Identity**.
- Each service has a dedicated Azure managed identity with scoped RBAC permissions.
- No static credentials exist anywhere in the deployment pipeline or runtime.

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
- Services within the AKS cluster communicate via **ClusterIP** — not exposed externally.
- **The network location of a caller is never trusted.** Synchronous calls are BFF → context only, each with a bearer
  token for that context's audience, validated by the context. There is no trusted user-context header.
- No service calls another service's API with a token. A non-user caller that cannot be avoided (the synthetic RPM feed)
  would use the client credentials grant with an application role; the monitoring milestone decides (ADR-018 §3).
- **No service mesh mTLS** — this is an explicit trade-off. Tokens authenticate every request; a service mesh would add
  transport-level mutual authentication for higher security requirements.

### Service Bus Messages
- Messages carry **correlation metadata** (correlationId, causationId, source) but **not user tokens**.
- Event consumers process messages under the service's own identity, not a user identity.
- Actions triggered by events (e.g., auto-creating a task from an alert) are recorded in audit as system-initiated with the source event correlation.

---

## Secret Management

### What Secrets Exist

| Secret | Stored In | Accessed By |
|---|---|---|
| SQL connection strings (per service DB) | Key Vault | Respective service via CSI Driver |
| Service Bus connection string | Key Vault | All event-producing/consuming services |
| FHIR service endpoint + credentials | Key Vault | Observation Service, FHIR Sync handler |
| Notification provider API keys (simulated) | Key Vault | Notification Service |
| TLS certificate for ingress | Key Vault (or cert-manager) | NGINX Ingress |

### Access Pattern
- **Secrets Store CSI Driver** mounts Key Vault secrets as files in pods.
- **Workload Identity** authenticates the CSI driver to Key Vault — no Key Vault access keys in the cluster.
- **No secrets in Kubernetes Secret objects from manifests.** SecretProviderClass CRDs point to Key Vault by reference.
- **Rotation:** Key Vault secrets can be rotated. CSI driver syncs on a configurable interval. Pod restart picks up new values.

### What Is NOT a Secret
- Service Bus topic/subscription names (config, not secret)
- FHIR base URL (config)
- Log level, feature flags (config via ConfigMap)

---

## Encryption in Transit and at Rest

| Layer | Encryption | Mechanism |
|---|---|---|
| Internet → Ingress | TLS 1.2+ | NGINX Ingress with cert-manager certificate |
| BFF → Backend services | Plaintext within cluster | Trusted cluster network (mesh would add mTLS) |
| Services → Azure SQL | TLS | Azure SQL enforces encrypted connections |
| Services → Cosmos DB | TLS | HTTPS-only endpoint |
| Services → Service Bus | TLS | AMQP over TLS |
| Services → Key Vault | TLS | HTTPS-only endpoint |
| Azure SQL at rest | AES-256 | Transparent Data Encryption (TDE), enabled by default |
| Cosmos DB at rest | AES-256 | Encryption at rest, enabled by default |
| Service Bus at rest | AES-256 | Enabled by default |
| Key Vault at rest | HSM-backed or software-backed keys | Azure-managed encryption |

---

## Audit Logging

The v2 audit log is built (#84): [audit-log.md](audit-log.md) describes what it records, how it is append-only and
how its hash chain is verified. The sections below are the original design; where they differ, audit-log.md is current.

### What Gets Audited

Every significant state change emits an audit event to the Audit Service via Service Bus:

- User sign-in (via BFF)
- Case creation and status changes
- Care plan activation and milestone updates
- Observation processing
- Alert raised, acknowledged, resolved
- Task created, assigned, completed
- Appointment booked, completed, missed
- Notification sent or failed
- Configuration changes (templates, thresholds)

### Reads of Patient Records (Access Auditing)

Reads change nothing, so no context publishes an event for them; the BFF reports them (#85, audit-log.md section 7).
After it has proxied a case-scoped read that the API answered with `2xx` (the case, its care plan, observations,
alerts, tasks, appointments or timeline), it publishes `PatientRecordAccessed`: the reader's user id, the case id, the
route template (never the URL as sent) and a purpose code from the role (`treatment`, `operations`, `unspecified`).
No names, no e-mail addresses, no clinical values.

- **Aggregated:** one record per user and case per 5 minutes (`Bff:AccessAudit:Window`), so a case page's dozen reads
  are one access, not a dozen records.
- **Not audited:** lists without a case (the case list, the work queue, the alert queue: many patients' summaries at
  once, not audited per item), reads of one item by its own id, the audit API itself, and writes (audited by the
  contexts' events). Denied, missing and failed reads are not accesses.
- **Best-effort:** the BFF has no outbox; events queued in its memory are lost if it crashes, and dropped (counted and
  logged) when Service Bus has been down long enough to fill the queue. The read is never refused for it.
- A test checks the audited routes against the OpenAPI contracts, so a new case-scoped read cannot go unaudited
  silently.

### Audit Event Structure

```json
{
  "id": "evt-a1b2c3d4",
  "caseId": "case-5678",
  "timestamp": "2026-03-27T14:30:00Z",
  "actor": "user:sarah.chen@contoso.com",
  "action": "MilestoneCompleted",
  "entityType": "Milestone",
  "entityId": "ms-9012",
  "correlationId": "corr-3456",
  "metadata": {
    "milestoneName": "Initial Outreach",
    "previousStatus": "in-progress",
    "newStatus": "completed"
  }
}
```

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

- **Field-level access control:** Patient contact information is only included in API responses for roles that need it (CareCoordinator, Clinician).
- **Log scrubbing:** Patient names, MRN, and contact details are never written to application logs. Logs reference entity IDs only.
- **Masked display:** SSN-like fields (synthetic) are masked in UI display (showing only last 4 digits).
- **Observation values in logs:** Vital sign values are not logged. Only observation IDs, types, and validation status are logged.
- **Audit payloads:** Reference entity IDs, not data values.

---

## Synthetic Data Policy

- All patient data is **generated**, not sourced from any real dataset.
- Synthetic data generator is a **separate tool** (`tools/synthetic-data-generator/`), not part of the runtime.
- Seed data is committed to the repo and clearly labeled as synthetic.
- No mechanism exists to import real patient data. The ingestion API accepts synthetic discharge bundles only.
- README, PRD, and all documentation state the synthetic-data-only policy explicitly.

---

## Logging Hygiene

### Structured Logging Format
```json
{
  "timestamp": "2026-03-27T14:30:00Z",
  "level": "Information",
  "message": "Observation processed successfully",
  "serviceId": "observation-service",
  "correlationId": "corr-3456",
  "traceId": "abc123",
  "spanId": "def456",
  "observationId": "obs-7890",
  "observationType": "blood-pressure",
  "caseId": "case-5678"
}
```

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

```mermaid
graph TB
    subgraph Internet[Untrusted: Internet]
        USER[User Browser]
        ATTACKER[Potential Attacker]
    end

    subgraph Edge[Edge: TLS Termination]
        NGINX[NGINX Ingress]
    end

    subgraph Cluster[Trusted: AKS Cluster Network]
        BFF[BFF]
        SERVICES[Backend Services]
    end

    subgraph Data[Data Plane: Private Endpoints]
        SQL[(Azure SQL)]
        COSMOS[(Cosmos DB)]
        SB[Service Bus]
        KV[Key Vault]
    end

    subgraph Control[Control Plane: CI/CD]
        GHA[GitHub Actions]
        AZ[Azure Resource Manager]
    end

    USER -->|HTTPS| NGINX
    ATTACKER -.->|blocked| NGINX
    NGINX --> BFF
    BFF --> SERVICES
    SERVICES --> SQL & COSMOS & SB
    SERVICES --> KV
    GHA -->|OIDC| AZ
```

| Boundary | Trust Level | Protection |
|---|---|---|
| Internet → Ingress | Untrusted | TLS, rate limiting, JWT validation |
| Ingress → BFF | Edge | Authentication required, role-based authorization |
| BFF → Backend | Untrusted (zero trust) | Bearer JWT per context audience, validated by every service; permission policies, deny by default |
| Services → Azure PaaS | Trusted (identity-based) | Workload Identity, private endpoints, RBAC |
| GitHub Actions → Azure | Controlled (CI/CD) | OIDC federation, no stored credentials |

---

## Abuse and Misuse Considerations

| Vector | Mitigation |
|---|---|
| Brute-force authentication | Entra ID handles lockout policies. BFF does not implement custom auth. |
| API abuse / high request rate | The BFF limits each user (or IP before sign-in) to 300 requests a minute on `/api` and `/bff` and refuses bodies over 1 MiB. |
| Cross-site request forgery | `SameSite=Strict` session cookie plus the `X-CSRF: 1` header on every `/api` and `/bff` request (#49). |
| Malformed observation data | Input validation on all fields. Data range checks. Invalid payloads rejected with 400. |
| Notification spam | Notification Service enforces per-case rate limits (max N notifications per hour). |
| Direct backend service access | Backend services are ClusterIP only. No external exposure. A direct call still needs a valid token for the context's audience. |
| SQL injection | EF Core parameterized queries. No raw SQL from user input. |
| XSS | React auto-escapes output. The BFF's strict CSP allows no inline or third-party script, and no token is reachable from JavaScript. |
| Unauthorized data access | Permission policies in every service, deny by default, authorization-matrix tests on every PR. Field-level filtering by role. |

---

## Healthcare-Specific Compliance Posture

### What This Project Demonstrates
- **HIPAA-aware design patterns:** audit trail, access control, encryption, minimum necessary principle, logging hygiene.
- **FHIR R4 alignment:** standards-based clinical data representation via Azure Health Data Services.
- **Azure security best practices:** Workload Identity, Key Vault, private endpoints, managed identity RBAC.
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

| # | Threat | Affected Component | Mitigation | Residual Risk |
|---|---|---|---|---|
| T1 | Stolen JWT used to access API | BFF, all services | Tokens never reach the browser, one audience per context (a token cannot be replayed against another context), `azp` must be the BFF, short token lifetime, validation on every request, IdP session revocation | Token valid for its own context until expiry if not revoked at IdP |
| T2 | SQL injection via API input | All SQL-backed services | EF Core parameterized queries, input validation, no raw SQL | Zero if EF Core is used correctly |
| T3 | Service Bus message replay | Event consumers | Idempotent consumers, processed-message dedup table, Service Bus duplicate detection | Replay within dedup window is caught; older replays may reprocess idempotently |
| T4 | DLQ message poisoning | Audit Service, Reporting | DLQ messages are inspected manually, not auto-replayed. Schema validation before processing. | Malicious DLQ message could cause consumer error on manual replay |
| T5 | Secret exposure in logs | All services | Log scrubbing, structured logging, no sensitive fields logged | Developer error could bypass scrubbing |
| T6 | RBAC bypass via role escalation | BFF, backend services | Role claims signed by the identity provider (not self-issued), every service validates the token and maps roles to permissions in code (ADR-018 §4), matrix and completeness tests on every PR | Misconfigured role assignment at the identity provider |
| T7 | Patient data in log output | All services | Logging hygiene policy, no PII fields in log statements, code review enforcement | Developer error in new code |
| T8 | Unauthorized FHIR access | FHIR Service | Entra ID auth required, Workload Identity scoped to FHIR Data Contributor, no public FHIR endpoint | Overly broad FHIR RBAC role |
| T9 | DDoS at ingress | NGINX Ingress | Rate limiting, Azure NSG, AKS node autoscaling | Large-scale DDoS may exceed mitigation (Azure DDoS Protection Standard is out of scope) |
| T10 | Compromised container image | AKS workloads | ACR image scanning (Defender), Trivy in CI pipeline, base image from Microsoft | Zero-day in base image before scan detects it |
| T11 | Cross-service data access | Backend services | Per-service databases, per-service managed identities, no shared credentials | Misconfigured RBAC granting access to wrong DB |
| T12 | CI/CD pipeline compromise | GitHub Actions, Azure | OIDC (no stored secrets), branch protection, required reviews, no force push to main | Compromised GitHub account with merge permissions |
