namespace CareBridge.Bff.Configuration;

/// <summary>
/// The BFF settings, section <c>Bff</c>. The AppHost sets them as environment variables (<c>Bff__Authority</c>, ...);
/// the client secret is never in a tracked file. The BFF fails to start when the authority or the client credentials
/// are missing (ADR-018 §3, "No mock authentication anywhere").
/// </summary>
public sealed class BffOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Bff";

    /// <summary>The default OIDC client ID: the confidential client of the Keycloak realm (infra/keycloak).</summary>
    public const string DefaultClientId = "carebridge-bff";

    /// <summary>The placeholder of <see cref="ApiScopeTemplate"/>.</summary>
    public const string AudiencePlaceholder = "{audience}";

    /// <summary>Gets or sets the OIDC authority (issuer), for example <c>http://localhost:8080/realms/carebridge</c>.</summary>
    public string? Authority { get; set; }

    /// <summary>
    /// Gets or sets the identity provider, which decides how the BFF gets a token per context audience (ADR-018 §3):
    /// <see cref="BffIdentityProvider.Keycloak"/> (the default, local) or <see cref="BffIdentityProvider.EntraExternalId"/>
    /// (Azure, #60).
    /// </summary>
    public BffIdentityProvider IdentityProvider { get; set; } = BffIdentityProvider.Keycloak;

    /// <summary>
    /// Gets or sets how a context audience becomes the scope the BFF asks for, with <see cref="AudiencePlaceholder"/> in
    /// it. Defaults to the audience itself for Keycloak, where each audience is an optional client scope of the BFF.
    /// Required for Entra External ID, where it is the API's delegated scope that infra/entra creates,
    /// <c>api://{tenant ID}/{audience}/access_as_user</c>.
    /// </summary>
    public string? ApiScopeTemplate { get; set; }

    /// <summary>Gets or sets the OIDC client ID.</summary>
    public string ClientId { get; set; } = DefaultClientId;

    /// <summary>Gets or sets the client secret. Comes from an Aspire secret parameter or Key Vault, never from a file.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the authority's metadata must be fetched over HTTPS. The AppHost turns it
    /// off for the local Keycloak container, which listens on plain HTTP.
    /// </summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>Gets or sets the sliding idle timeout of a session (ADR-018 §1: 30 minutes).</summary>
    public TimeSpan SessionIdleTimeout { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Gets or sets the absolute lifetime of a session, however active it is (ADR-018 §1: 8 hours).</summary>
    public TimeSpan SessionAbsoluteLifetime { get; set; } = TimeSpan.FromHours(8);

    /// <summary>Gets or sets how long before its expiry the session's access token is refreshed.</summary>
    public TimeSpan TokenRefreshThreshold { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets the v2 bounded-context APIs the BFF routes to, by context name in kebab case (<c>care-management</c>).
    /// Each gets the route <c>/api/{name}/{**rest}</c>, forwarded to <c>{address}/api/{rest}</c> with an access token
    /// for its audience. Empty until the first context ships (M3).
    /// </summary>
    public Dictionary<string, BffContextOptions> Contexts { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets the routes to the legacy v0.6 stack, kept until each cutover.</summary>
    public BffLegacyOptions Legacy { get; set; } = new();

    /// <summary>Gets or sets how the SPA is served.</summary>
    public BffSpaOptions Spa { get; set; } = new();

    /// <summary>Gets or sets the per-user rate limit of the <c>/api</c> and <c>/bff</c> endpoints.</summary>
    public BffRateLimitOptions RateLimiting { get; set; } = new();

    /// <summary>Gets or sets the largest request body the BFF accepts, in bytes. Default 1 MiB.</summary>
    public long MaxRequestBodySize { get; set; } = 1024 * 1024;

    /// <summary>Gets or sets how the Data Protection key ring is protected at rest.</summary>
    public BffDataProtectionOptions DataProtection { get; set; } = new();

    /// <summary>Gets or sets the access auditing of case-scoped reads (#85).</summary>
    public BffAccessAuditOptions AccessAudit { get; set; } = new();

    /// <summary>Gets the scope that asks for a token for <paramref name="audience"/>.</summary>
    /// <param name="audience">The context audience, for example <c>carebridge-care-management</c>.</param>
    /// <returns>The scope.</returns>
    public string ScopeFor(string audience)
    {
        ArgumentException.ThrowIfNullOrEmpty(audience);
        return (ApiScopeTemplate ?? AudiencePlaceholder).Replace(AudiencePlaceholder, audience, StringComparison.Ordinal);
    }
}

/// <summary>The identity provider of the BFF (ADR-018 §2).</summary>
public enum BffIdentityProvider
{
    /// <summary>
    /// Keycloak (local, CI): one token per audience through standard token exchange (RFC 8693) of the session's access
    /// token.
    /// </summary>
    Keycloak,

    /// <summary>
    /// Microsoft Entra External ID (Azure): one token per audience by redeeming the session's refresh token for the
    /// API's scope, which is how Entra issues tokens for more than one resource. The sign-in also asks for
    /// <c>offline_access</c>, without which Entra issues no refresh token.
    /// </summary>
    EntraExternalId,
}

/// <summary>Protection at rest of the BFF's Data Protection key ring, which lives in the BFF's database (ADR-018 §1).</summary>
public sealed class BffDataProtectionOptions
{
    /// <summary>
    /// Gets or sets the versionless identifier of the Key Vault key that wraps the key ring, for example
    /// <c>https://cb-dev-kv-xxxxxx.vault.azure.net/keys/bff-dataprotection</c>. The AppHost sets it in Azure (#60); the
    /// BFF's managed identity needs wrap and unwrap rights on the key. When it is not set (locally) the keys are stored
    /// unwrapped, as before.
    /// </summary>
    public Uri? KeyVaultKeyUri { get; set; }
}

/// <summary>
/// The access auditing of case-scoped reads (#85, <c>AccessAudit/</c>): at most one <c>patient-record-accessed</c> event
/// per user and case per <see cref="Window"/>.
/// </summary>
public sealed class BffAccessAuditOptions
{
    /// <summary>The default aggregation window.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(5);

    /// <summary>The longest aggregation window the validator accepts.</summary>
    public static readonly TimeSpan MaxWindow = TimeSpan.FromHours(1);

    /// <summary>
    /// Gets or sets how long after an audited read of a case the same user's further reads of it are not audited again
    /// (default 5 minutes). Zero audits every read.
    /// </summary>
    public TimeSpan Window { get; set; } = DefaultWindow;

    /// <summary>
    /// Gets or sets how many access events may wait for Service Bus. When the queue is full (the namespace has been
    /// unreachable for long), further events are dropped, logged and counted; the reads themselves still succeed.
    /// </summary>
    public int QueueCapacity { get; set; } = 10_000;
}

/// <summary>A v2 context API behind the BFF.</summary>
public sealed class BffContextOptions
{
    /// <summary>
    /// Gets or sets the audience of the context's tokens. Defaults to <c>carebridge-{name}</c>, the client of the
    /// context in the realm (ADR-018 §3).
    /// </summary>
    public string? Audience { get; set; }

    /// <summary>
    /// Gets or sets the address of the context API. Defaults to <c>https+http://{name}</c>, which Aspire service
    /// discovery resolves from the AppHost reference.
    /// </summary>
    public string? Address { get; set; }
}

/// <summary>The legacy v0.6 routes (ADR-013 strangler fig).</summary>
public sealed class BffLegacyOptions
{
    /// <summary>
    /// The legacy API path prefixes that the legacy SPA calls, each removed from here at the cutover of the context
    /// that replaces it (rewrite plan §4). The care-management cutover (#68) removed <c>/api/cases</c>: cases and care
    /// plans are served by the care-management context under <c>/api/care-management</c>, and only the per-case
    /// sub-resources of the legacy services that are not cut over yet still go to the legacy gateway. The monitoring
    /// cutover (#76) removed <c>/api/cases/{caseId}/observations</c>, <c>/api/cases/{caseId}/alerts</c> and
    /// <c>/api/alerts</c>: observations and alerts are served by the monitoring context under <c>/api/monitoring</c>. The
    /// coordination cutover (#83) removed <c>/api/cases/{caseId}/tasks</c>, <c>/api/cases/{caseId}/appointments</c>,
    /// <c>/api/tasks</c> and <c>/api/appointments</c>: tasks and appointments are served by the coordination context under
    /// <c>/api/coordination</c>, and notifications by the notifications context under <c>/api/notifications</c> (the
    /// legacy gateway never routed the notification service). The audit context (#84) removed <c>/api/audit</c>: its
    /// route <c>/api/audit/...</c> takes the prefix, so the legacy audit log list is no longer reachable through the BFF
    /// (the per-case <c>/api/cases/{caseId}/audit</c> still is, until the audit and insights cutover, #89).
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultApiPaths =
    [
        "/api/cases/{caseId}/timeline",      // insights (reporting service)
        "/api/cases/{caseId}/audit",         // audit (audit service)
        "/api/dashboard",                    // insights
    ];

    /// <summary>
    /// Gets or sets the address of the legacy gateway. When it is not set, the BFF has no legacy routes.
    /// </summary>
    public string? GatewayAddress { get; set; }

    /// <summary>
    /// Gets or sets the legacy API path prefixes; <see langword="null"/> means <see cref="DefaultApiPaths"/>. A prefix
    /// is literal segments, optionally with a route parameter between two of them (<c>/api/cases/{caseId}/timeline</c>).
    /// </summary>
    public IReadOnlyList<string>? ApiPaths { get; set; }

    /// <summary>
    /// Gets or sets the address of the legacy SPA's Vite dev server, served under <c>/legacy/</c> in Aspire run mode.
    /// </summary>
    public string? UiAddress { get; set; }

    /// <summary>Gets the effective legacy API path prefixes.</summary>
    public IReadOnlyList<string> EffectiveApiPaths => ApiPaths ?? DefaultApiPaths;
}

/// <summary>How the BFF serves the SPA.</summary>
public sealed class BffSpaOptions
{
    /// <summary>
    /// Gets or sets the address of the Vite dev server. When set (Aspire run mode), every path that is not an API,
    /// BFF or health endpoint is proxied to it, the HMR WebSocket included, and the CSP allows what the dev server
    /// injects inline. When not set, the built SPA is served from <see cref="RootPath"/>.
    /// </summary>
    public string? DevServerAddress { get; set; }

    /// <summary>
    /// Gets or sets the folder that holds the SPA build (<c>src/Frontend/dist</c>), absolute or relative to the content
    /// root. The container image gets it at <c>wwwroot</c>.
    /// </summary>
    public string RootPath { get; set; } = "wwwroot";
}

/// <summary>The fixed-window rate limit per user (<c>sub</c>), or per IP address for anonymous callers.</summary>
public sealed class BffRateLimitOptions
{
    /// <summary>Gets or sets the number of requests a user may make per window.</summary>
    public int PermitLimit { get; set; } = 300;

    /// <summary>Gets or sets the window.</summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
}
