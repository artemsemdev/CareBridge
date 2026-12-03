namespace CareBridge.BuildingBlocks.Security.Authentication;

/// <summary>
/// The trust configuration of a service, section <see cref="SectionName"/>. None of it is secret: the service validates
/// tokens with the authority's public signing keys. The AppHost sets every value (<c>WithCareBridgeIdentity</c> in
/// <c>CareBridge.Hosting</c>); in Azure they come from the deployment. There are no defaults: a service whose authority,
/// audience or authorized party is missing does not start (ADR-018 §3).
/// </summary>
public sealed class CareBridgeSecurityOptions
{
    /// <summary>The configuration section: <c>CareBridge:Security</c>.</summary>
    public const string SectionName = "CareBridge:Security";

    /// <summary>
    /// Gets or sets the OIDC authority. The handler downloads the discovery document and signing keys (JWKS) from it,
    /// and, unless <see cref="Issuer"/> is set, accepts only tokens whose <c>iss</c> is the issuer the discovery document
    /// names. Locally <c>http://localhost:{port}/realms/carebridge</c>; in Azure the Entra External ID tenant,
    /// <c>https://{subdomain}.ciamlogin.com/{tenant ID}/v2.0</c>.
    /// </summary>
    public string? Authority { get; set; }

    /// <summary>
    /// Gets or sets the only accepted <c>iss</c>, when it differs in form from the authority. Optional: without it the
    /// issuer comes from the authority's discovery document (Keycloak, where the two are the same URL). Entra External ID
    /// publishes its discovery document under the tenant's subdomain but issues tokens as
    /// <c>https://{tenant ID}.ciamlogin.com/{tenant ID}/v2.0</c>; the AppHost sets that value in Azure, so a token is
    /// accepted only from that exact issuer.
    /// </summary>
    public string? Issuer { get; set; }

    /// <summary>
    /// Gets or sets the context audience the service accepts: <c>carebridge-care-management</c> in the local realm, the
    /// API app registration's client ID in Entra External ID (v2 tokens carry the client ID in <c>aud</c>). A token for
    /// another context is rejected, so it cannot be replayed here.
    /// </summary>
    public string? Audience { get; set; }

    /// <summary>
    /// Gets or sets the only client allowed to call the service: tokens must carry it in <c>azp</c>. It is the BFF's client
    /// ID: <c>carebridge-bff</c> in the local realm, the BFF app registration's client ID in Entra External ID.
    /// </summary>
    public string? AuthorizedParty { get; set; }

    /// <summary>
    /// Gets the machine clients that may call the service with a client credentials token of their own (ADR-018 §3,
    /// #73): their client IDs, which such a token carries in <c>azp</c>. Empty by default, so only the BFF's user tokens
    /// are accepted. Only monitoring trusts one, the device simulator (<c>carebridge-device-simulator</c>), in run mode. A
    /// machine client's token may carry application roles only (<see cref="ApplicationRoles"/>), and a token from
    /// <see cref="AuthorizedParty"/> none of them, so a role of the one kind never reaches the other.
    /// </summary>
    public IList<string> MachineClients { get; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether the authority may be a plain HTTP URL. It is always allowed in the
    /// Development environment. Set it only for a local identity provider, as the AppHost does for Keycloak.
    /// </summary>
    public bool AllowHttpMetadata { get; set; }

    /// <summary>
    /// Gets or sets the tolerated clock difference between the identity provider and the service when checking
    /// <c>exp</c> and <c>nbf</c>. The default is 30 seconds (the JwtBearer default is 5 minutes).
    /// </summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromSeconds(30);
}
