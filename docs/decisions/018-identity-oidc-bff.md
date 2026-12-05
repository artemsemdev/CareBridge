# ADR-018: Identity — OIDC BFF, Keycloak Locally, Entra External ID in Azure, Zero-Trust Services

**Status:** Accepted
**Date:** 2026-12-02
**Deciders:** Solution architect
**Related:** [Rewrite plan](../v2/rewrite-plan.md) (F2, §3.1–3.3), [ADR-013](013-strangler-fig-rewrite.md), [#30](https://github.com/artemsemdev/CareBridge/issues/30), [#11 Epic](https://github.com/artemsemdev/CareBridge/issues/11). Replaces the identity model of ADR-009 (trusted user-context headers).

## Context

CareBridge v0.6 has no authentication or authorization (finding F2):

- The gateway injects a fabricated `CareCoordinator` principal (`sub=dev-user`) into every unauthenticated request (`src/gateway/CareBridge.Gateway/Program.cs`, lines 81–101). The `Auth:UseMockAuth` flag **defaults to `true`** when configuration is missing (line 84), so a deployment that forgets the setting fails open.
- No service calls `AddAuthentication` or `AddAuthorization`. Every service listens on its own port (5010–5070) and answers anonymous calls. The gateway forwards no tokens (lines 103–106), and services "trust the BFF's user context".
- Some actors come from the client. For example, alert acknowledgement records `request.Actor ?? "care-coordinator"` from the request body (`src/services/caregap-engine/CareBridge.CareGapEngine/Program.cs`, line 132).
- `docs/architecture/security-and-compliance.md` describes an RBAC matrix and Entra ID login, but none of it exists in code.

**Threat.** Anyone who can reach a service port, or a gateway deployed without the flag, can read and change patient-shaped data. The audit trail cannot attribute actions to real people because every caller is `dev-user` or a name it typed itself. Role escalation needs no exploit, because there are no roles to escalate. The data is synthetic (ADR-010), but CareBridge is shown as a reference implementation, so these gaps would be its most visible flaw.

Constraints: one maintainer; the system must run fully offline with `aspire run`; the Azure demo must offer one login per persona at no license cost; and services must not trust the network (rewrite plan §3.2: "zero trust between BFF and services").

## Decision

### 1. Browser ↔ BFF: Backend-for-Frontend per RFC 10017

The `bff` service follows the BFF pattern in [RFC 10017 / BCP 212, *OAuth 2.0 for Browser-Based Applications*](https://www.rfc-editor.org/rfc/rfc10017.html) §6.1, published August 2026 as the final form of `draft-ietf-oauth-browser-based-apps`.

- **Confidential OIDC client.** The BFF runs the authorization code flow with PKCE (`S256`) and authenticates to the token endpoint with a client secret locally and a certificate or federated credential in Azure (amended by #60: a client secret kept in Key Vault, see [Amendments](#amendments)). It uses the ASP.NET Core OpenID Connect handler. There is no implicit flow and no ROPC.
- **Cookie session.** The session cookie is named with the `__Host-` prefix and is `HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/`, with no `Domain` (RFC 10017 §6.1.3.2). The SPA shell is static and anonymous, so `Strict` does not break deep links: the first API call after navigation is same-site. Sessions have an idle timeout of 30 minutes (sliding) and an absolute lifetime of 8 hours.
- **Tokens stay on the server.** Access, refresh and ID tokens are kept in a server-side ticket store (`ITicketStore` over the BFF's own database). The cookie holds only an opaque session key. Data Protection keys are persisted (Key Vault–protected in Azure). `/bff/user` returns display claims and the user's permissions, never tokens.
- **CSRF.** Every `/api/*` and `/bff/*` request must carry the custom header `X-CSRF: 1`; otherwise the BFF returns `401`. The custom header triggers a CORS preflight, and the BFF has no CORS policy, so cross-site callers cannot send it (§6.1.3.3.2). `SameSite=Strict` is defense in depth.
- **Same origin.** The BFF serves the SPA build and the API from one origin. YARP proxies `/api/{context}/*` to the services and attaches the access token for the target audience. The SPA never sees a token or an IdP URL other than through `/bff/login` and `/bff/logout`.
- **Logout** revokes the server-side session and performs RP-initiated logout at the IdP.

### 2. Identity providers

| Environment | IdP | Configuration as code |
|---|---|---|
| Local, CI, tests | **Keycloak** as a container via `Aspire.Hosting.Keycloak` | `infra/keycloak/carebridge-realm.json`, imported with `WithRealmImport`. It defines the realm roles, the `bff` client (PKCE required), one client scope with an audience mapper per context, and the four persona users. Secrets and demo passwords are Aspire secret parameters, injected as environment variables and referenced as `${...}` placeholders in the realm file. None are committed. |
| Azure | **Microsoft Entra External ID** (external tenant) | An idempotent Microsoft Graph script in `infra/entra/` creates the app registrations (BFF plus one API per context, each with its app roles) and the persona users. "Require user assignment" is on, so only assigned demo accounts can sign in. Passwords live in Key Vault. |

Both IdPs emit roles in a `roles` claim. The services read only `roles`, `sub`, `name` and `aud`, so the same code runs against either IdP. In Entra External ID, app roles are supported in external tenants and appear in the `roles` claim. The core offer is free for the first 50,000 MAU, which covers a demo.

### 3. BFF ↔ services: zero trust

- **Every service validates the JWT itself** with `JwtBearer`. It checks the signature (JWKS from the authority), `iss`, `exp`/`nbf`, and the **context audience** (`carebridge-care-management`, `-monitoring`, `-coordination`, `-notifications`, `-audit`, `-insights`). It also checks that `azp` is the BFF client. The network location of the caller is never trusted.
- **One token per audience.** The BFF obtains a separate token for each downstream audience. Locally it uses Keycloak standard token exchange (RFC 8693, supported since Keycloak 26.2). In Entra it redeems the refresh token for the target API's scope. The BFF caches these tokens server-side. A token stolen from one context cannot be replayed against another.
- **Policy-based authorization, deny by default.** `FallbackPolicy = RequireAuthenticatedUser`. Every endpoint declares exactly one permission policy (`RequireAuthorization(Permissions.Cases.Write)`). A shared building block maps roles to permissions as specified by the matrix below. The IdP issues roles; permissions exist only in code. Resource-based handlers (for example, "only the assignee completes a task") may narrow access further, but never widen it.
- **`AllowAnonymous` is allowed only on the health probes that ServiceDefaults maps (`/health/live` and `/health/ready`).** In the BFF it is also allowed on the static SPA shell and the `/bff/login`, `/bff/logout` and `/signin-oidc` callbacks.
- **The actor comes only from the token.** Audit records and domain events take `sub` from the validated principal. Request bodies never carry an actor.
- **Service-to-service.** Synchronous calls are BFF → service only (§3.1), and asynchronous messages run under each service's managed identity (Service Bus), so no service calls another service's API with a token. A non-user caller that cannot be avoided, the only expected one being the synthetic RPM feed, uses the client credentials grant with an application role (`Observations.Ingest`). In Entra External ID, M2M authentication is a billed add-on, so in Azure that feed may publish through Service Bus instead. The monitoring milestone decides.
- **No mock authentication anywhere.** No code path creates a principal. Services and the BFF **fail to start** if their authority or audience is not configured. The legacy middleware is deleted at the M2 BFF cutover. Tests use real tokens, either from Keycloak (Testcontainers) or minted by a test signing key that the real `JwtBearer` handler validates.

### 4. Persona → role → permission matrix

| Persona | Role (`roles` claim) | Responsibility |
|---|---|---|
| **Cora** | `CareCoordinator` | Runs the caseload day to day: outreach, tasks, appointments, alert triage |
| **Dr. Lee** | `Clinician` | Clinical review of escalated cases, observations and care plans |
| **Omar** | `OpsManager` | Team workload, SLA dashboards, configuration, demo reset |
| **Ava** | `Auditor` | Independent review of the tamper-evident audit log |

| Capability | Permission | Cora | Dr. Lee | Omar | Ava |
|---|---|:-:|:-:|:-:|:-:|
| Cases: read | `cases.read` | ✓ | ✓ | ✓ | — |
| Cases: create, update, assign, close | `cases.write` | ✓ | — | — | — |
| Care plans and milestones: read | `careplans.read` | ✓ | ✓ | ✓ | — |
| Care plans: activate/adjust; milestones: complete/skip | `careplans.write` | ✓ | ✓ | — | — |
| Observations: read | `observations.read` | ✓ | ✓ | — | — |
| Observations: record (manual) | `observations.record` | ✓ | ✓ | — | — |
| Alerts: read | `alerts.read` | ✓ | ✓ | ✓ | — |
| Alerts: acknowledge, escalate, resolve | `alerts.triage` | ✓ | ✓ | — | — |
| Tasks and appointments: read | `coordination.read` | ✓ | ✓ | ✓ | — |
| Tasks and appointments: create, complete, schedule | `coordination.write` | ✓ | — | — | — |
| Tasks: reassign between coordinators | `coordination.assign` | ✓ | — | ✓ | — |
| Notifications: own in-app inbox | `notifications.inbox` | ✓ | ✓ | ✓ | ✓ |
| Notifications: send/retry outbound | `notifications.send` | ✓ | — | ✓ | — |
| Dashboard and timelines | `insights.read` | ✓ | ✓ | ✓ | — |
| Audit: read | `audit.read` | — | — | ✓ | ✓ |
| Audit: verify hash chain | `audit.verify` | — | — | — | ✓ |
| Audit: export | `audit.export` | — | — | — | ✓ |
| Admin: templates and thresholds | `admin.config` | — | — | ✓ | — |
| Admin: demo data reset | `admin.demo-reset` | — | — | ✓ | — |

**Deviations from `docs/product/user-personas.md` and the legacy matrix in `security-and-compliance.md`:**

- The personas are renamed for the v2 demo: Sarah Chen → Cora, Dr. James Rivera → Dr. Lee, Maria Thompson → Omar. The personas document is updated when the demo logins ship (M2).
- **Auditor (Ava) is new.** The audit context (§3.1) is a compliance boundary that needs an independent reviewer. Ava sees only audit data, which is PHI-minimized (IDs, not clinical values), plus her own inbox. She gets no case access, for separation of duties.
- **PlatformAdmin (Alex Kumar) is dropped as an application role.** Health, dead-letter queues and traces are operator concerns handled in the Aspire dashboard and Azure Monitor under Azure RBAC, not in the app. Template and threshold configuration and the demo reset move to `OpsManager`.
- **Least privilege is tightened compared with the legacy matrix.** OpsManager loses individual observation readings (aggregates come through insights), Clinicians lose appointment writes and audit-trail access, and OpsManager gains `coordination.assign` for workload balancing, as the personas document describes.

### 5. How it is tested (per the ADR-019 strategy)

- **Authorization-matrix tests (PR gate).** The matrix above is mirrored in one code artifact (`AuthorizationMatrix`: route + method → permission). An xUnit v3 theory runs every persona against every endpoint through `WebApplicationFactory`, using real JWT validation. Allowed personas must not get `403`; all others must get `403`; anonymous callers must get `401`. A **completeness test** enumerates `EndpointDataSource` in each service and the BFF and fails if any endpoint has no matrix entry, no permission policy, or `AllowAnonymous` outside the allow-list.
- **Token validation tests.** Wrong audience (another context's token), wrong issuer, expired token, missing `azp`, or an `alg` other than the expected one each produce `401`.
- **BFF tests.** The cookie has the right attributes and prefix. A request without `X-CSRF` is rejected. No response body or header reaching the browser contains a JWT. Logout invalidates the server-side session.
- **E2E (Playwright against Aspire + Keycloak).** Each persona logs in through the real Keycloak login page. The test asserts the navigation that persona sees and confirms that one forbidden action is denied. The PR runs a smoke test; the on-demand full run (`e2e-full.yml`) covers the full set. After deployment, the same journeys run against Entra External ID.

## Consequences

**Positive:**

- F2 is closed in code, not in documentation. Every request is authenticated, authorized against a reviewed matrix, and attributable to a real `sub`.
- Tokens cannot be stolen through XSS because they never reach the browser. CSRF is mitigated by the custom header plus `SameSite`.
- Even without the BFF, a service is not an open door, because it accepts only correctly scoped tokens. This supports the STRIDE model and the OWASP ASVS L2 baseline (§3.3).
- Local development is offline and free, and the realm is reproducible from git. The Azure demo uses a managed CIAM at no cost for demo volumes.

**Negative:**

- The system runs two IdPs, so claim shapes, logout behavior and token acquisition differ slightly. This is contained by reading only standard claims and by running the E2E journeys against both.
- The BFF becomes stateful (session store, token cache, Data Protection keys) and must be scaled with that state in mind.
- Getting one token per audience adds token-endpoint round trips and caching logic to the BFF.
- `Aspire.Hosting.Keycloak` is still a preview package, and its realm import is for local development only (not `aspire publish`/`deploy`). That matches our use, but it may break between Aspire releases.
- Every new endpoint needs a matrix entry before CI passes. This friction is intended.

## Amendments

**#60, 2026-12-02: the BFF's credential in Azure is a client secret kept in Key Vault.** §1 expected a certificate or
federated credential. A federated identity credential with a managed identity requires the managed identity and the app
registration to be in the same tenant, and the BFF's app registration lives in the external tenant while its managed
identity lives in the subscription's workforce tenant. `infra/entra/setup-entra.ps1` therefore creates a client secret
with Microsoft Graph and writes it straight into the environment's Key Vault; the BFF's container app reads it through
a Key Vault reference with its own managed identity. The secret is never a deployment parameter, a Bicep value or part
of the Container App specification, and it is rotated by rerunning the script. A certificate would have the same
storage problem (Key Vault) plus renewal, so it buys nothing here. Also from #60: in Azure the Data Protection keys are
kept in the BFF's database and wrapped with a Key Vault key (the platform's own key ring is turned off), and the BFF
asks Entra for `offline_access`, because Entra issues refresh tokens only then. See
[Identity and Access](../architecture/identity.md).

**#203, 2026-12-03: the context audience and issuer in Entra External ID.** §3 names the context audiences
`carebridge-<context>`. Those are the audiences in Keycloak; Entra's v2 access tokens carry the API app registration's
client ID in `aud` (the identifier URI `api://<tenant ID>/carebridge-<context>` only selects the scope), so in Azure each
context API's audience is that client ID and `azp` is the BFF app registration's client ID. The issuer is configured
explicitly as `https://<tenant ID>.ciamlogin.com/<tenant ID>/v2.0`, because Entra External ID publishes its discovery
document under the tenant's subdomain while naming the tenant ID as the issuer; a configured issuer is the only one
accepted. Roles are unchanged: `setup-entra.ps1` creates the realm's role names as app roles, emitted in `roles`. See
[Identity and Access](../architecture/identity.md#what-the-context-apis-validate).

**#73, 2026-12-03: the synthetic RPM feed uses the client credentials grant.** §3 left the choice between client
credentials and Service Bus to the monitoring milestone. The device simulator (`tools/DeviceSimulator`) is a confidential
Keycloak client, `carebridge-device-simulator`, whose service account holds one client role of the monitoring audience,
`Observations.Ingest`. In code an application role maps to permissions separately from the persona matrix of §4,
which stays unchanged: `Observations.Ingest` grants the observations record permission and nothing else. A context
accepts a machine client's token only if it lists the client in `CareBridge:Security:MachineClients` (monitoring does,
through the AppHost) and the token carries application roles only; a BFF token may carry none. The simulator runs in
`aspire run` only, so Entra's billed M2M add-on is not needed; the Entra counterpart (an app role with allowed member
type Applications on the monitoring API) is documented in `infra/entra/README.md`, not created. See
[Security](../developer/security.md#6-client-credentials).

**#100, 2026-12-05: a one-click demo sign-in, for local demo runs only.** §1 has the user authenticate at the identity
provider, and the BFF never handle a password. For the demo's persona landing page the BFF may now fill in Keycloak's
login form itself for a synthetic persona (`POST /bff/demo/sign-in`): it runs the same authorization code flow with
PKCE, state, nonce and `login_hint`, posts the persona's generated password from an Aspire secret parameter, and hands
the browser its own `/signin-oidc` callback, so the handler creates the session as after any sign-in and no token or
password reaches the browser. It is not ROPC: the realm still has direct access grants off. It is off by default
(`Bff:DemoSignIn:Enabled`), set by the AppHost in run mode only (`AppHost:DemoSignIn`), and the BFF refuses to start with
it outside `Development` or with Entra External ID. See the [BFF README](../../src/Bff/CareBridge.Bff/README.md#demo-sign-in)
and the [threat model](../security/threat-model.md) (T-E2-10 to T-E2-12, T-E4-5, R13).

**#99, 2026-12-05: a second machine client, the demo reset.** The synthetic data generator (`tools/SyntheticData`)
populates the demo through the care-management, monitoring and coordination APIs. It uses the same pattern: Keycloak
client `carebridge-synthetic-data`, with the client role `SyntheticData.Generate` of the three audiences and one token
per audience. The role maps to the permissions a coordinator and a clinician use to populate a case, and to no audit,
insights or notification permission. The three contexts list it in `CareBridge:Security:MachineClients`. Unlike the
simulator it is published, as a manually triggered Container Apps job. Its Entra app registration is created by hand,
and its secret is a Key Vault reference (`infra/entra/README.md`).

## Alternatives Considered

**Duende BFF Security Framework:** This is a mature implementation of the same pattern (session management, CSRF header, YARP integration). It was rejected because Duende.BFF is free only for development, testing and personal projects, and production use requires a commercial license (it is sold with the Duende IdentityServer tiers). A public demo that anyone can fork should not depend on license eligibility. The pattern needs only a few hundred lines on top of the ASP.NET Core OIDC/cookie handlers and YARP. Duende's design informs ours.

**Tokens in the SPA (public client with PKCE):** This was rejected. RFC 10017 §6 presents its patterns "in decreasing order of security" and puts the browser-based OAuth client last (§6.3). Malicious script running in the app can exfiltrate tokens or silently obtain new ones. Refresh tokens in browser storage widen the blast radius further. It would also expose the access token and IdP details to every page script.

**mTLS-only service trust:** This was rejected. mTLS proves which *workload* is calling, not which *user* or *permission*, so services would again rely on forwarded headers for the user, which is the v0.6 flaw. On Azure Container Apps it would also mean running certificates or a mesh for six services. Workload identity (managed identity) covers machine-to-Azure trust; JWTs cover user trust.

**Entra ID / External ID everywhere, including local:** This was rejected because of offline and developer friction. Contributors would need a tenant, internet access and seeded users before `aspire run` works, CI would depend on a cloud tenant, and tests would be slower and flakier. Keycloak gives the same OIDC contract offline. Entra External ID is used where a managed IdP adds value: the hosted demo.

## References

- [RFC 10017 — OAuth 2.0 for Browser-Based Applications (BCP 212)](https://www.rfc-editor.org/rfc/rfc10017.html), §6.1 Backend for Frontend
- [RFC 9700 — Best Current Practice for OAuth 2.0 Security](https://www.rfc-editor.org/rfc/rfc9700.html)
- [RFC 7636 — PKCE](https://www.rfc-editor.org/rfc/rfc7636.html) · [RFC 8693 — OAuth 2.0 Token Exchange](https://www.rfc-editor.org/rfc/rfc8693.html) · [OpenID Connect Core 1.0](https://openid.net/specs/openid-connect-core-1_0.html)
- [Aspire Keycloak integration](https://aspire.dev/integrations/security/keycloak/) · [Keycloak realm import/export](https://www.keycloak.org/server/importExport) · [Keycloak token exchange](https://www.keycloak.org/securing-apps/token-exchange)
- [Microsoft Entra External ID overview](https://learn.microsoft.com/entra/external-id/external-identities-overview) · [App roles in external tenants](https://learn.microsoft.com/entra/external-id/customers/how-to-use-app-roles-customers) · [External ID pricing](https://learn.microsoft.com/entra/external-id/external-identities-pricing)
- [ASP.NET Core policy-based authorization](https://learn.microsoft.com/aspnet/core/security/authorization/policies) · [JWT bearer authentication](https://learn.microsoft.com/aspnet/core/security/authentication/configure-jwt-bearer-authentication)
- [Duende BFF documentation (licensing)](https://docs.duendesoftware.com/bff/)
