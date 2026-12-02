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
    /// and accepts only tokens whose <c>iss</c> is the issuer the discovery document names. Locally
    /// <c>http://localhost:{port}/realms/carebridge</c>; in Azure the Entra External ID tenant.
    /// </summary>
    public string? Authority { get; set; }

    /// <summary>
    /// Gets or sets the context audience the service accepts, for example <c>carebridge-care-management</c>. A token for
    /// another context is rejected, so it cannot be replayed here.
    /// </summary>
    public string? Audience { get; set; }

    /// <summary>
    /// Gets or sets the only client allowed to call the service: tokens must carry it in <c>azp</c>. It is the BFF's client
    /// ID, <c>carebridge-bff</c>.
    /// </summary>
    public string? AuthorizedParty { get; set; }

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
