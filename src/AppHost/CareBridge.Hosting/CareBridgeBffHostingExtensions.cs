using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Dotnet;
using Azure.Provisioning;
using Azure.Provisioning.AppContainers;
using Azure.Provisioning.KeyVault;
using Azure.Provisioning.Primitives;
using Azure.Provisioning.ServiceBus;

namespace CareBridge.Hosting;

/// <summary>
/// AppHost helpers for the v2 BFF (#49, ADR-018 §1): its database and migrator on the shared PostgreSQL server, the BFF
/// project on the browser-facing URL, and the references that give it the identity provider, the SPA dev server and the
/// context APIs. Every setting is an environment variable in the BFF's <c>Bff</c> configuration section.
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

    /// <summary>
    /// The name of the publish-mode parameter that holds the OIDC authority: the Entra External ID tenant,
    /// <c>https://{subdomain}.ciamlogin.com/{tenant ID}/v2.0</c> (#60).
    /// </summary>
    public const string AuthorityParameterName = "bff-oidc-authority";

    /// <summary>
    /// The name of the publish-mode parameter that holds the BFF's client ID: the application (client) ID of its app
    /// registration in the external tenant, which <c>infra/entra</c> prints. Not a secret.
    /// </summary>
    public const string ClientIdParameterName = "bff-oidc-client-id";

    /// <summary>
    /// The name of the publish-mode parameter that holds the external tenant's ID, part of every API scope
    /// (<c>api://{tenant ID}/{audience}/access_as_user</c>). Not a secret.
    /// </summary>
    public const string TenantIdParameterName = "entra-tenant-id";

    /// <summary>
    /// The name of the Key Vault secret that holds the BFF's client secret. <c>infra/entra</c> writes it; the BFF's
    /// container app reads it through a Key Vault reference with its own identity, so it is never a deployment
    /// parameter or a value in the Container App spec (#60).
    /// </summary>
    public const string ClientSecretName = "bff-oidc-client-secret";

    /// <summary>The scope template of the APIs that <c>infra/entra</c> registers, with the tenant ID and audience placeholders.</summary>
    public const string EntraApiScopeTemplate = "api://{0}/{{audience}}/access_as_user";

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
        ArgumentNullException.ThrowIfNull(postgres);
        return builder.AddCareBridgeBff(projectPath, migratorProjectPath, bffUrl, new CareBridgeFlexibleServer(postgres));
    }

    /// <summary>
    /// Adds the BFF on the PostgreSQL server of the AppHost's target, as
    /// <see cref="AddCareBridgeBff(IDistributedApplicationBuilder, string, string, Uri, IResourceBuilder{AzurePostgresFlexibleServerResource})"/>
    /// describes. On the Kubernetes target (#116) its migrator is a Job that Helm runs before the BFF is installed or
    /// upgraded, the BFF has readiness and liveness probes, and it trusts the forwarded headers of the proxy that terminates
    /// TLS in front of it.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="projectPath">Path of <c>CareBridge.Bff.csproj</c>, relative to the AppHost directory.</param>
    /// <param name="migratorProjectPath">Path of <c>CareBridge.Bff.Migrator.csproj</c>, relative to the AppHost directory.</param>
    /// <param name="bffUrl">The browser-facing base URL, <c>AppHost:BffUrl</c>.</param>
    /// <param name="postgres">The shared PostgreSQL server.</param>
    /// <returns>The BFF's resources.</returns>
    public static CareBridgeBffResources AddCareBridgeBff(
        this IDistributedApplicationBuilder builder,
        string projectPath,
        string migratorProjectPath,
        Uri bffUrl,
        ICareBridgeDatabaseServer postgres)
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
            .WaitFor(database)
            .WithPostgresPoolCap(database, CareBridgePostgresConnectionBudget.MigratorMaxPoolSize)
            .PublishAsMigrationJob();

        var bff = builder.AddDotnetProject(BffResourceName, projectPath, ExcludeLaunchProfile)
            .WithHttpEndpoint(name: HttpEndpointName)
            .WithHttpHealthCheck(CareBridgeHostingExtensions.ReadinessPath, endpointName: HttpEndpointName)
            .WithExternalHttpEndpoints()
            .WithReference(database)
            .WaitFor(database)
            .WaitForCompletion(migrator)
            .WithPostgresPoolCap(database, CareBridgePostgresConnectionBudget.BffMaxPoolSize)
            .PublishWithRevisionRollback();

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
            // flag and the OIDC redirect URI depend on; on Kubernetes the proxy in front of the BFF does (#116).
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
    /// Points the BFF at a Keycloak realm outside the application (the Kubernetes target, #116): the authority parameter,
    /// the confidential client's ID and its secret parameter, and HTTP metadata, because the cluster's Keycloak listens on
    /// plain HTTP inside the cluster.
    /// </summary>
    /// <param name="bff">The BFF.</param>
    /// <param name="identity">The resources returned by <see cref="CareBridgeIdentityHostingExtensions.AddCareBridgeExternalKeycloak"/>.</param>
    /// <returns>The BFF.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithExternalKeycloak(
        this IResourceBuilder<DotnetProjectResource> bff,
        CareBridgeExternalKeycloakResources identity)
    {
        ArgumentNullException.ThrowIfNull(bff);
        ArgumentNullException.ThrowIfNull(identity);

        return bff
            .WithEnvironment("Bff__Authority", identity.Authority)
            .WithEnvironment("Bff__ClientId", CareBridgeIdentityHostingExtensions.BffClientId)
            .WithEnvironment("Bff__ClientSecret", identity.BffClientSecret)
            .WithEnvironment("Bff__RequireHttpsMetadata", "false");
    }

    /// <summary>
    /// Turns on the BFF's one-click demo sign-in (#100, run mode only): <c>Bff__DemoSignIn__Enabled</c> and, for each
    /// persona of the realm, its user name and its generated password parameter (<c>keycloak-cora-password</c>, ...), under
    /// the persona's key (<c>cora</c>, <c>dr-lee</c>, <c>omar</c>, <c>ava</c>). The BFF fills in Keycloak's login form with
    /// them when a visitor picks a persona on the landing page; the browser never receives a password. The BFF accepts the
    /// setting only in the Development environment, which run mode sets.
    /// </summary>
    /// <param name="bff">The BFF.</param>
    /// <param name="identity">The resources returned by <see cref="CareBridgeIdentityHostingExtensions.AddCareBridgeKeycloak"/>.</param>
    /// <returns>The BFF.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithDemoSignIn(
        this IResourceBuilder<DotnetProjectResource> bff,
        CareBridgeIdentityResources identity)
    {
        ArgumentNullException.ThrowIfNull(bff);
        ArgumentNullException.ThrowIfNull(identity);

        bff.WithEnvironment("Bff__DemoSignIn__Enabled", "true");
        foreach (var persona in CareBridgeIdentityHostingExtensions.Personas)
        {
            var key = DemoPersonaKey(persona.UserName);
            bff.WithEnvironment($"Bff__DemoSignIn__Personas__{key}__UserName", persona.UserName)
                .WithEnvironment($"Bff__DemoSignIn__Personas__{key}__Password", identity.PersonaPasswords[persona.UserName]);
        }

        return bff;
    }

    /// <summary>The key of a persona in the BFF's demo sign-in and the SPA: the user name in kebab case, <c>dr.lee</c> to <c>dr-lee</c>.</summary>
    /// <param name="userName">The Keycloak user name.</param>
    /// <returns>The key.</returns>
    public static string DemoPersonaKey(string userName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        return userName.Replace('.', '-');
    }

    /// <summary>
    /// Points the BFF at Microsoft Entra External ID (publish mode, ADR-018 §2, #60):
    /// <list type="bullet">
    /// <item><description>
    /// The authority, client ID and tenant ID are non-secret deployment parameters (<see cref="AuthorityParameterName"/>,
    /// <see cref="ClientIdParameterName"/>, <see cref="TenantIdParameterName"/>), printed by <c>infra/entra</c> and
    /// shared with the context APIs, which validate the BFF's tokens with them (<paramref name="entra"/>, #203).
    /// </description></item>
    /// <item><description>
    /// The client secret is a Key Vault reference to <see cref="ClientSecretName"/>, which <c>infra/entra</c> writes
    /// into the vault: the container app resolves it with the BFF's managed identity, so the value is never a Bicep
    /// parameter or part of the Container App spec. A federated credential is not possible here: Entra accepts a
    /// managed identity as an app's credential only when both are in the same tenant, and the BFF's app registration
    /// lives in the external tenant (docs/architecture/identity.md).
    /// </description></item>
    /// <item><description>
    /// Tokens per audience come from the refresh token, for the scope <see cref="EntraApiScopeTemplate"/>.
    /// </description></item>
    /// <item><description>
    /// The Data Protection key ring stays in the BFF's database and is wrapped with <paramref name="dataProtectionKeyUri"/>;
    /// the Container Apps platform's own Data Protection setting is turned off, so there is one key ring.
    /// </description></item>
    /// <item><description>
    /// The BFF's identity gets Key Vault Secrets User (to read the reference) and Key Vault Crypto Service Encryption
    /// User (to wrap and unwrap with the key), on the vault; nothing else in the vault.
    /// </description></item>
    /// </list>
    /// </summary>
    /// <param name="bff">The BFF.</param>
    /// <param name="entra">The external tenant's parameters from <c>AddCareBridgeEntraExternalId</c>.</param>
    /// <param name="keyVault">The environment's Key Vault.</param>
    /// <param name="dataProtectionKeyUri">The versionless identifier of the Key Vault key that wraps the key ring.</param>
    /// <returns>The BFF.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithEntraExternalId(
        this IResourceBuilder<DotnetProjectResource> bff,
        CareBridgeEntraExternalIdResources entra,
        IResourceBuilder<AzureKeyVaultResource> keyVault,
        BicepOutputReference dataProtectionKeyUri)
    {
        ArgumentNullException.ThrowIfNull(bff);
        ArgumentNullException.ThrowIfNull(entra);
        ArgumentNullException.ThrowIfNull(keyVault);
        ArgumentNullException.ThrowIfNull(dataProtectionKeyUri);

        return bff
            .WithEnvironment("Bff__IdentityProvider", "EntraExternalId")
            .WithEnvironment("Bff__Authority", entra.Authority)
            .WithEnvironment("Bff__ClientId", entra.BffClientId)
            .WithEnvironment("Bff__ClientSecret", keyVault.GetSecret(ClientSecretName))
            .WithEnvironment("Bff__ApiScopeTemplate", ReferenceExpression.Create($"api://{entra.TenantId}/{{audience}}/access_as_user"))
            .WithEnvironment("Bff__DataProtection__KeyVaultKeyUri", dataProtectionKeyUri)
            .WithRoleAssignments(keyVault, KeyVaultBuiltInRole.KeyVaultSecretsUser, KeyVaultBuiltInRole.KeyVaultCryptoServiceEncryptionUser)
            .PublishAsAzureContainerApp((_, app) => DisablePlatformDataProtection(app));
    }

    /// <summary>
    /// Drops <c>runtime.dotnet.autoConfigureDataProtection</c>, which Aspire sets on every .NET container app (the
    /// platform's default is off): the BFF keeps its key ring in its database, wrapped with Key Vault, and a second,
    /// platform-managed key ring would only blur which keys protect the sessions. The AppHost publish-model tests check
    /// the generated Bicep, so a change in how Aspire sets it does not go unnoticed.
    /// </summary>
    private static void DisablePlatformDataProtection(ContainerApp app) =>
        ((ProvisionableConstruct)app.Configuration).ProvisionableProperties.Remove("AutoConfigureDataProtection");

    /// <summary>
    /// Routes a v2 context through the BFF: <c>/api/{name}/{**rest}</c> to the context API's <c>/api/{rest}</c> with a
    /// token for <paramref name="audience"/>. The API is found by service discovery under its resource name.
    /// </summary>
    /// <remarks>
    /// The BFF waits for the API to be healthy (run mode). The SPA and the E2E tests reach a context only through the
    /// BFF, so a healthy BFF has to mean its routes answer; otherwise the first requests after a cold start fail while a
    /// context still waits for its broker or database.
    /// </remarks>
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
            .WaitFor(api)
            .WithEnvironment($"Bff__Contexts__{name}__Audience", audience ?? CareBridgeIdentityHostingExtensions.AudienceFor(name));
    }

    /// <summary>
    /// Feeds the BFF's live hub (#81, ADR-020): the BFF gets <c>ConnectionStrings:messaging</c>, starts once the namespace
    /// is ready and reads its own subscription <c>bff</c>, which the AppHost declares on each
    /// topic it pushes (<c>AddCareBridgeIntegrationEvent&lt;T&gt;(..., "bff")</c>).
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>
    /// In Azure its managed identity gets Azure Service Bus Data Receiver on the namespace for the live updates; the only
    /// thing it publishes, the access events, adds Data Sender (<see cref="WithAccessAuditing"/>).
    /// </description></item>
    /// <item><description>
    /// The BFF hosts SignalR itself, so its container app is capped at one replica (<c>maxReplicas: 1</c>): with two, a
    /// browser's negotiate and connect requests could reach different replicas, and each event, read once from the
    /// competing-consumer subscription, would reach only the clients of the replica that read it. Azure SignalR Service
    /// removes the cap (ADR-020).
    /// </description></item>
    /// </list>
    /// </remarks>
    /// <param name="bff">The BFF.</param>
    /// <param name="serviceBus">The Service Bus namespace.</param>
    /// <returns>The BFF.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithLiveUpdates(
        this IResourceBuilder<DotnetProjectResource> bff,
        IResourceBuilder<AzureServiceBusResource> serviceBus)
    {
        ArgumentNullException.ThrowIfNull(serviceBus);
        return bff.WithLiveUpdates(new CareBridgeServiceBus(serviceBus));
    }

    /// <summary>
    /// Feeds the BFF's live hub from the namespace of the AppHost's target (#81, #116), as
    /// <see cref="WithLiveUpdates(IResourceBuilder{DotnetProjectResource}, IResourceBuilder{AzureServiceBusResource})"/>
    /// describes. On Kubernetes the BFF's Deployment has one replica, the publisher's default, for the same reason.
    /// </summary>
    /// <param name="bff">The BFF.</param>
    /// <param name="broker">The namespace.</param>
    /// <returns>The BFF.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithLiveUpdates(
        this IResourceBuilder<DotnetProjectResource> bff,
        ICareBridgeMessageBroker broker)
    {
        ArgumentNullException.ThrowIfNull(bff);
        ArgumentNullException.ThrowIfNull(broker);

        broker.Connect(bff, ServiceBusBuiltInRole.AzureServiceBusDataReceiver);

        if (bff.ApplicationBuilder.ExecutionContext.IsPublishMode && broker is CareBridgeServiceBus)
        {
            bff.PublishAsAzureContainerApp((_, app) => app.Template.Scale.MaxReplicas = 1);
        }

        return bff;
    }

    /// <summary>
    /// Lets the BFF publish the access events of case-scoped reads (#85): the audit context's
    /// <c>PatientRecordAccessed</c>, on the topic the AppHost declares with
    /// <c>AddCareBridgeIntegrationEvent&lt;PatientRecordAccessed&gt;("audit")</c>. The BFF gets
    /// <c>ConnectionStrings:messaging</c> (once, if <see cref="WithLiveUpdates"/> has not given it already) and, in Azure,
    /// Azure Service Bus Data Sender on the namespace.
    /// </summary>
    /// <remarks>
    /// Aspire assigns Service Bus roles on the namespace, not on one topic, so the BFF's identity could send to any topic
    /// of the namespace. A topic-scoped role assignment would need hand-written Bicep; docs/architecture/audit-log.md,
    /// section 7, lists it among the known limits.
    /// </remarks>
    /// <param name="bff">The BFF.</param>
    /// <param name="serviceBus">The Service Bus namespace.</param>
    /// <returns>The BFF.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithAccessAuditing(
        this IResourceBuilder<DotnetProjectResource> bff,
        IResourceBuilder<AzureServiceBusResource> serviceBus)
    {
        ArgumentNullException.ThrowIfNull(serviceBus);
        return bff.WithAccessAuditing(new CareBridgeServiceBus(serviceBus));
    }

    /// <summary>
    /// Lets the BFF publish the access events of case-scoped reads (#85) on the namespace of the AppHost's target (#116), as
    /// <see cref="WithAccessAuditing(IResourceBuilder{DotnetProjectResource}, IResourceBuilder{AzureServiceBusResource})"/>
    /// describes.
    /// </summary>
    /// <param name="bff">The BFF.</param>
    /// <param name="broker">The namespace.</param>
    /// <returns>The BFF.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithAccessAuditing(
        this IResourceBuilder<DotnetProjectResource> bff,
        ICareBridgeMessageBroker broker)
    {
        ArgumentNullException.ThrowIfNull(bff);
        ArgumentNullException.ThrowIfNull(broker);

        return broker.Connect(bff, ServiceBusBuiltInRole.AzureServiceBusDataSender);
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

    private static void ExcludeLaunchProfile(ProjectResourceOptions options) => options.ExcludeLaunchProfile = true;
}

/// <summary>The AppHost resources of the BFF, as added by <see cref="CareBridgeBffHostingExtensions.AddCareBridgeBff"/>.</summary>
/// <param name="Database">The BFF's database, resource <c>bff-db</c>, on the PostgreSQL server of the AppHost's target.</param>
/// <param name="Migrator">The run-to-completion migrator, resource <c>bff-migrator</c>.</param>
/// <param name="Bff">The BFF, resource <c>bff</c>.</param>
public sealed record CareBridgeBffResources(
    IResourceBuilder<IResourceWithConnectionString> Database,
    IResourceBuilder<DotnetProjectResource> Migrator,
    IResourceBuilder<DotnetProjectResource> Bff);
