using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Dotnet;

namespace CareBridge.Hosting;

/// <summary>
/// AppHost helpers for the v2 BFF (#49, ADR-018 §1): its database and migrator on the shared PostgreSQL server, the BFF
/// project on the browser-facing URL, and the references that give it the identity provider, the SPA dev server, the
/// context APIs and, until the cutovers, the legacy stack. Every setting is an environment variable in the BFF's
/// <c>Bff</c> configuration section.
/// </summary>
public static class CareBridgeBffHostingExtensions
{
    /// <summary>The resource name of the BFF.</summary>
    public const string BffResourceName = "bff";

    /// <summary>The resource name of the BFF's database; also its connection name.</summary>
    public const string DatabaseResourceName = "bff-db";

    /// <summary>The resource name of the BFF's migrator.</summary>
    public const string MigratorResourceName = "bff-migrator";

    /// <summary>The browser-facing HTTPS endpoint (run mode), on the port of <c>AppHost:BffUrl</c>.</summary>
    public const string HttpsEndpointName = "https";

    /// <summary>The plain HTTP endpoint: health probes, and the ingress target in Azure Container Apps.</summary>
    public const string HttpEndpointName = "http";

    /// <summary>The name of the publish-mode parameter that holds the OIDC authority (Entra External ID, #60).</summary>
    public const string AuthorityParameterName = "bff-oidc-authority";

    /// <summary>The name of the publish-mode secret parameter that holds the OIDC client secret (#60 replaces it).</summary>
    public const string ClientSecretParameterName = "bff-oidc-client-secret";

    /// <summary>
    /// Adds the BFF: database <see cref="DatabaseResourceName"/> (PostgreSQL database <c>bff</c>), migrator
    /// <see cref="MigratorResourceName"/> and project <see cref="BffResourceName"/>, which starts after the migrator has
    /// exited with code 0. In run mode the BFF listens on <paramref name="bffUrl"/> (HTTPS with the ASP.NET Core
    /// development certificate), the URL the realm's redirect URIs are built from, and runs in the Development
    /// environment. When published, it has one external HTTP endpoint behind the Container Apps ingress, which
    /// terminates TLS, and trusts the ingress's forwarded headers.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="projectPath">Path of <c>CareBridge.Bff.csproj</c>, relative to the AppHost directory.</param>
    /// <param name="migratorProjectPath">Path of <c>CareBridge.Bff.Migrator.csproj</c>, relative to the AppHost directory.</param>
    /// <param name="bffUrl">The browser-facing base URL, <c>AppHost:BffUrl</c>.</param>
    /// <param name="postgres">The shared PostgreSQL server added with <c>AddCareBridgePostgres</c>.</param>
    /// <returns>The BFF's resources.</returns>
    public static CareBridgeBffResources AddCareBridgeBff(
        this IDistributedApplicationBuilder builder,
        string projectPath,
        string migratorProjectPath,
        Uri bffUrl,
        IResourceBuilder<AzurePostgresFlexibleServerResource> postgres)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(migratorProjectPath);
        ArgumentNullException.ThrowIfNull(bffUrl);
        ArgumentNullException.ThrowIfNull(postgres);
        if (!bffUrl.IsAbsoluteUri || bffUrl.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("The BFF URL must be an absolute https URL, for example https://localhost:7100.", nameof(bffUrl));
        }

        var database = postgres.AddDatabase(DatabaseResourceName, "bff");

        var migrator = builder.AddDotnetProject(MigratorResourceName, migratorProjectPath, ExcludeLaunchProfile)
            .WithReference(database)
            .WaitFor(database);

        var bff = builder.AddDotnetProject(BffResourceName, projectPath, ExcludeLaunchProfile)
            .WithHttpEndpoint(name: HttpEndpointName)
            .WithHttpHealthCheck(CareBridgeHostingExtensions.ReadinessPath, endpointName: HttpEndpointName)
            .WithExternalHttpEndpoints()
            .WithReference(database)
            .WaitFor(database)
            .WaitForCompletion(migrator);

        if (builder.ExecutionContext.IsRunMode)
        {
            // The port the realm's redirect URIs use ({BffUrl}/signin-oidc). Kestrel serves it with the ASP.NET Core
            // development certificate (`dotnet dev-certs https --trust`). Not proxied: Kestrel itself listens on the
            // port, so it stays fixed even where Aspire randomizes proxied ports (the testing builder, --isolated).
            bff.WithHttpsEndpoint(port: bffUrl.Port, name: HttpsEndpointName, isProxied: false)
                .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development");
        }
        else
        {
            // Container Apps terminates TLS at its ingress and forwards X-Forwarded-Proto, which the cookie's Secure
            // flag and the OIDC redirect URI depend on.
            bff.WithEnvironment("ASPNETCORE_FORWARDEDHEADERS_ENABLED", "true");
        }

        return new CareBridgeBffResources(database, migrator, bff);
    }

    /// <summary>
    /// Points the BFF at the local Keycloak realm (run mode): the authority, the confidential client's ID and generated
    /// secret, and HTTP metadata, because the container listens on plain HTTP. The BFF waits for Keycloak.
    /// </summary>
    /// <param name="bff">The BFF.</param>
    /// <param name="identity">The resources returned by <see cref="CareBridgeIdentityHostingExtensions.AddCareBridgeKeycloak"/>.</param>
    /// <returns>The BFF.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithKeycloak(
        this IResourceBuilder<DotnetProjectResource> bff,
        CareBridgeIdentityResources identity)
    {
        ArgumentNullException.ThrowIfNull(bff);
        ArgumentNullException.ThrowIfNull(identity);

        return bff
            .WithEnvironment("Bff__Authority", identity.Authority)
            .WithEnvironment("Bff__ClientId", CareBridgeIdentityHostingExtensions.BffClientId)
            .WithEnvironment("Bff__ClientSecret", identity.BffClientSecret)
            .WithEnvironment("Bff__RequireHttpsMetadata", "false")
            .WaitFor(identity.Keycloak);
    }

    /// <summary>
    /// Points the BFF at a deployed identity provider (publish mode): the authority and client secret are deployment
    /// parameters until #60 moves the BFF to Entra External ID with a certificate or federated credential.
    /// </summary>
    /// <param name="bff">The BFF.</param>
    /// <returns>The BFF.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithIdentityProviderParameters(this IResourceBuilder<DotnetProjectResource> bff)
    {
        ArgumentNullException.ThrowIfNull(bff);

        var builder = bff.ApplicationBuilder;
        var authority = builder.AddParameter(AuthorityParameterName);
        var clientSecret = builder.AddParameter(ClientSecretParameterName, secret: true);

        return bff
            .WithEnvironment("Bff__Authority", authority)
            .WithEnvironment("Bff__ClientId", CareBridgeIdentityHostingExtensions.BffClientId)
            .WithEnvironment("Bff__ClientSecret", clientSecret);
    }

    /// <summary>
    /// Routes a v2 context through the BFF: <c>/api/{name}/{**rest}</c> to the context API's <c>/api/{rest}</c> with a
    /// token for <paramref name="audience"/>. The API is found by service discovery under its resource name.
    /// </summary>
    /// <param name="bff">The BFF.</param>
    /// <param name="api">The context API added by <c>AddCareBridgeContext</c>; its resource name is the context name.</param>
    /// <param name="audience">
    /// The audience; defaults to <see cref="CareBridgeIdentityHostingExtensions.AudienceFor"/>, <c>carebridge-{name}</c>,
    /// the audience the context validates with <c>WithCareBridgeIdentity</c>.
    /// </param>
    /// <returns>The BFF.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithContextRoute(
        this IResourceBuilder<DotnetProjectResource> bff,
        IResourceBuilder<DotnetProjectResource> api,
        string? audience = null)
    {
        ArgumentNullException.ThrowIfNull(bff);
        ArgumentNullException.ThrowIfNull(api);

        var name = api.Resource.Name;
        return bff
            .WithReference(api)
            .WithEnvironment($"Bff__Contexts__{name}__Audience", audience ?? CareBridgeIdentityHostingExtensions.AudienceFor(name));
    }

    /// <summary>
    /// Serves the SPA from its Vite dev server through the BFF (run mode), the HMR WebSocket included, so the browser
    /// uses only the BFF's origin.
    /// </summary>
    /// <param name="bff">The BFF.</param>
    /// <param name="devServer">The Vite app resource.</param>
    /// <param name="endpointName">Its HTTP endpoint.</param>
    /// <returns>The BFF.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithSpaDevServer(
        this IResourceBuilder<DotnetProjectResource> bff,
        IResourceBuilder<IResourceWithEndpoints> devServer,
        string endpointName = "http")
    {
        ArgumentNullException.ThrowIfNull(bff);
        ArgumentNullException.ThrowIfNull(devServer);

        return bff.WithEnvironment("Bff__Spa__DevServerAddress", devServer.GetEndpoint(endpointName));
    }

    /// <summary>Routes the legacy API paths through the BFF to the legacy gateway, until each cutover.</summary>
    /// <param name="bff">The BFF.</param>
    /// <param name="gateway">The legacy gateway.</param>
    /// <returns>The BFF.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithLegacyGateway(
        this IResourceBuilder<DotnetProjectResource> bff,
        IResourceBuilder<IResourceWithEndpoints> gateway)
    {
        ArgumentNullException.ThrowIfNull(bff);
        ArgumentNullException.ThrowIfNull(gateway);

        return bff.WithEnvironment("Bff__Legacy__GatewayAddress", gateway.GetEndpoint("http"));
    }

    /// <summary>Serves the legacy SPA's Vite dev server under <c>/legacy/</c> through the BFF.</summary>
    /// <param name="bff">The BFF.</param>
    /// <param name="legacyUi">The legacy Vite app resource, started with base path <c>/legacy/</c>.</param>
    /// <returns>The BFF.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithLegacyUi(
        this IResourceBuilder<DotnetProjectResource> bff,
        IResourceBuilder<IResourceWithEndpoints> legacyUi)
    {
        ArgumentNullException.ThrowIfNull(bff);
        ArgumentNullException.ThrowIfNull(legacyUi);

        return bff.WithEnvironment("Bff__Legacy__UiAddress", legacyUi.GetEndpoint("http"));
    }

    private static void ExcludeLaunchProfile(ProjectResourceOptions options) => options.ExcludeLaunchProfile = true;
}

/// <summary>The AppHost resources of the BFF, as added by <see cref="CareBridgeBffHostingExtensions.AddCareBridgeBff"/>.</summary>
/// <param name="Database">The BFF's database, resource <c>bff-db</c>.</param>
/// <param name="Migrator">The run-to-completion migrator, resource <c>bff-migrator</c>.</param>
/// <param name="Bff">The BFF, resource <c>bff</c>.</param>
public sealed record CareBridgeBffResources(
    IResourceBuilder<AzurePostgresFlexibleServerDatabaseResource> Database,
    IResourceBuilder<DotnetProjectResource> Migrator,
    IResourceBuilder<DotnetProjectResource> Bff);
