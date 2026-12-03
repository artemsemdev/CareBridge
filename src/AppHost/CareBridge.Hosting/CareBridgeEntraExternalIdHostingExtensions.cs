using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace CareBridge.Hosting;

/// <summary>
/// AppHost helper for the identity provider in Azure (publish mode, ADR-018 §2, #60, #203): Microsoft Entra External ID,
/// configured by <c>infra/entra/setup-entra.ps1</c>. Nothing here is a resource or a secret: the tenant's authority, its
/// ID and the client IDs of the app registrations are non-secret deployment parameters, printed by the script. The BFF
/// signs in with them (<see cref="CareBridgeBffHostingExtensions.WithEntraExternalId"/>), and every context API validates
/// the BFF's tokens with them (<see cref="CareBridgeIdentityHostingExtensions.WithCareBridgeIdentity(CareBridgeContextResources, ICareBridgeIdentityProvider)"/>).
/// </summary>
public static class CareBridgeEntraExternalIdHostingExtensions
{
    /// <summary>The suffix of a context API's client ID parameter: <c>{context}-api-client-id</c>.</summary>
    public const string ApiClientIdParameterSuffix = "-api-client-id";

    /// <summary>
    /// Adds the external tenant's deployment parameters, shared by the BFF and the context APIs: the authority
    /// (<see cref="CareBridgeBffHostingExtensions.AuthorityParameterName"/>), the BFF's client ID
    /// (<see cref="CareBridgeBffHostingExtensions.ClientIdParameterName"/>) and the tenant ID
    /// (<see cref="CareBridgeBffHostingExtensions.TenantIdParameterName"/>). Call it once, in publish mode; each context
    /// adds its own API client ID parameter when it trusts the tenant.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <returns>The tenant's parameters.</returns>
    public static CareBridgeEntraExternalIdResources AddCareBridgeEntraExternalId(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return new CareBridgeEntraExternalIdResources(
            builder.AddParameter(CareBridgeBffHostingExtensions.AuthorityParameterName),
            builder.AddParameter(CareBridgeBffHostingExtensions.ClientIdParameterName),
            builder.AddParameter(CareBridgeBffHostingExtensions.TenantIdParameterName));
    }

    /// <summary>
    /// Gets the name of the parameter that holds a context API's client ID: <c>{context}-api-client-id</c>, for example
    /// <c>care-management-api-client-id</c>. <c>setup-entra.ps1</c> prints the value as
    /// <c>CAREBRIDGE_{CONTEXT}_API_CLIENT_ID</c> (<c>CAREBRIDGE_CARE_MANAGEMENT_API_CLIENT_ID</c>), which
    /// <c>scripts/azure/deploy.sh</c> passes as <c>Parameters__{context}-api-client-id</c>.
    /// </summary>
    /// <param name="contextName">The context name in kebab case.</param>
    /// <returns>The parameter name.</returns>
    public static string ApiClientIdParameterNameFor(string contextName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contextName);
        return contextName + ApiClientIdParameterSuffix;
    }
}

/// <summary>
/// The external tenant's deployment parameters, as added by
/// <see cref="CareBridgeEntraExternalIdHostingExtensions.AddCareBridgeEntraExternalId"/>, and how a context API trusts
/// the tenant in Azure.
/// </summary>
/// <param name="Authority">
/// The tenant's OIDC authority, <c>https://{subdomain}.ciamlogin.com/{tenant ID}/v2.0</c>: where the discovery document
/// and the signing keys are published. Parameter <c>bff-oidc-authority</c>.
/// </param>
/// <param name="BffClientId">The BFF app registration's client ID, the only authorized party (<c>azp</c>). Parameter <c>bff-oidc-client-id</c>.</param>
/// <param name="TenantId">The external tenant's ID. Parameter <c>entra-tenant-id</c>.</param>
public sealed record CareBridgeEntraExternalIdResources(
    IResourceBuilder<ParameterResource> Authority,
    IResourceBuilder<ParameterResource> BffClientId,
    IResourceBuilder<ParameterResource> TenantId) : ICareBridgeIdentityProvider
{
    /// <summary>
    /// Gets the issuer (<c>iss</c>) of the tenant's v2 tokens, <c>https://{tenant ID}.ciamlogin.com/{tenant ID}/v2.0</c>.
    /// It differs from <see cref="Authority"/> in its host: Entra External ID publishes the discovery document under the
    /// tenant's subdomain and names the tenant ID as the issuer.
    /// </summary>
    public ReferenceExpression Issuer => ReferenceExpression.Create($"https://{TenantId}.ciamlogin.com/{TenantId}/v2.0");

    /// <summary>
    /// Makes a context API trust the tenant (ADR-018 §3), as environment variables for the <c>CareBridge:Security</c>
    /// section: the authority (signing keys from its discovery document), exactly <see cref="Issuer"/> as the issuer, the
    /// API app registration's client ID as the audience (v2 tokens carry the client ID in <c>aud</c>, not the identifier
    /// URI) from the new parameter <c>{context}-api-client-id</c>, the BFF's client ID as the only authorized party, and
    /// HTTPS metadata only. The context must be one of the realm's audiences, because <c>setup-entra.ps1</c> registers an
    /// API for each of them and for nothing else.
    /// </summary>
    /// <typeparam name="TResource">The service resource.</typeparam>
    /// <param name="service">The context API.</param>
    /// <param name="contextName">The context name in kebab case.</param>
    /// <returns>The same resource builder.</returns>
    /// <exception cref="ArgumentException">The context's audience is not one of the realm's audiences.</exception>
    public IResourceBuilder<TResource> ConfigureContextApi<TResource>(IResourceBuilder<TResource> service, string contextName)
        where TResource : IResourceWithEnvironment, IResourceWithWaitSupport
    {
        ArgumentNullException.ThrowIfNull(service);
        CareBridgeIdentityHostingExtensions.EnsureKnownAudience(CareBridgeIdentityHostingExtensions.AudienceFor(contextName));

        var apiClientId = service.ApplicationBuilder.AddParameter(CareBridgeEntraExternalIdHostingExtensions.ApiClientIdParameterNameFor(contextName));
        const string section = CareBridgeIdentityHostingExtensions.SecuritySection;

        return service
            .WithEnvironment($"{section}__Authority", Authority)
            .WithEnvironment($"{section}__Issuer", Issuer)
            .WithEnvironment($"{section}__Audience", apiClientId)
            .WithEnvironment($"{section}__AuthorizedParty", BffClientId)
            .WithEnvironment($"{section}__AllowHttpMetadata", "false");
    }
}
