using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace CareBridge.Hosting;

/// <summary>
/// AppHost helper for the local identity provider (ADR-018 §2): Keycloak with the CareBridge realm imported from
/// <c>infra/keycloak/carebridge-realm.json</c>. The realm file holds no credential. The persona passwords, the BFF
/// client secret and the machine clients' secrets are generated Aspire secret parameters, passed to the container as
/// environment variables and referenced in the realm file as Keycloak <c>${VARIABLE}</c> import placeholders.
/// </summary>
public static class CareBridgeIdentityHostingExtensions
{
    /// <summary>The resource name of the Keycloak container.</summary>
    public const string KeycloakResourceName = "keycloak";

    /// <summary>The name of the realm in the realm file.</summary>
    public const string RealmName = "carebridge";

    /// <summary>The client ID of the BFF, a confidential client (authorization code flow with PKCE only).</summary>
    public const string BffClientId = "carebridge-bff";

    /// <summary>The name of the secret parameter that holds the BFF client secret.</summary>
    public const string BffClientSecretParameterName = "keycloak-bff-secret";

    /// <summary>The environment variable the realm file reads the BFF client secret from.</summary>
    public const string BffClientSecretVariable = "CAREBRIDGE_BFF_CLIENT_SECRET";

    /// <summary>
    /// The environment variable the realm file reads the BFF base URL from. The BFF client's redirect URI is
    /// <c>{url}/signin-oidc</c> and its post-logout redirect URI is <c>{url}/signout-callback-oidc</c>, the defaults
    /// of the ASP.NET Core OpenID Connect handler.
    /// </summary>
    public const string BffUrlVariable = "CAREBRIDGE_BFF_URL";

    /// <summary>
    /// The client ID of the remote-monitoring device simulator (#73): a confidential client with a service account and the
    /// client credentials grant only, whose application role <c>Observations.Ingest</c> lets it record readings in
    /// monitoring and nothing else.
    /// </summary>
    public const string DeviceSimulatorClientId = "carebridge-device-simulator";

    /// <summary>
    /// The client ID of the synthetic data generator and demo reset (#99, tools/SyntheticData): a confidential client with a
    /// service account and the client credentials grant only, whose application role <c>SyntheticData.Generate</c> lets it
    /// populate the demo through the care management, monitoring and coordination APIs, with one token per audience.
    /// </summary>
    public const string SyntheticDataClientId = "carebridge-synthetic-data";

    /// <summary>
    /// The configuration section a machine client reads its client credentials from, as an environment variable prefix:
    /// <c>Authority</c>, <c>ClientId</c>, <c>ClientSecret</c>, <c>Scope</c> and <c>AllowHttpMetadata</c>
    /// (<see cref="WithCareBridgeClientCredentials{TResource}"/>).
    /// </summary>
    public const string ClientCredentialsSection = "CareBridge__ClientCredentials";

    // The configuration section of the security building block (CareBridgeSecurityOptions.SectionName), as an
    // environment variable prefix. The AppHost does not reference the service-side building block.
    internal const string SecuritySection = "CareBridge__Security";

    /// <summary>
    /// Gets the context audiences (ADR-018 §3). Each is a client in the realm and an optional client scope of the BFF
    /// with an audience mapper, so the BFF can exchange its token for one token per audience.
    /// </summary>
    public static IReadOnlyList<string> Audiences { get; } =
    [
        "carebridge-care-management",
        "carebridge-monitoring",
        "carebridge-coordination",
        "carebridge-notifications",
        "carebridge-audit",
        "carebridge-insights",
    ];

    /// <summary>Gets the four demo persona accounts of the realm (ADR-018 §4).</summary>
    public static IReadOnlyList<CareBridgePersonaAccount> Personas { get; } =
    [
        new("cora", "keycloak-cora-password", "CAREBRIDGE_PERSONA_CORA_PASSWORD"),
        new("dr.lee", "keycloak-dr-lee-password", "CAREBRIDGE_PERSONA_DR_LEE_PASSWORD"),
        new("omar", "keycloak-omar-password", "CAREBRIDGE_PERSONA_OMAR_PASSWORD"),
        new("ava", "keycloak-ava-password", "CAREBRIDGE_PERSONA_AVA_PASSWORD"),
    ];

    /// <summary>
    /// Gets the machine clients of the realm (ADR-018 §3, #73, #99): confidential clients that call context APIs with
    /// client credentials tokens of their own, one per audience.
    /// </summary>
    public static IReadOnlyList<CareBridgeMachineClientAccount> MachineClients { get; } =
    [
        new(DeviceSimulatorClientId, ["carebridge-monitoring"], "keycloak-device-simulator-secret", "CAREBRIDGE_DEVICE_SIMULATOR_CLIENT_SECRET"),
        new(
            SyntheticDataClientId,
            ["carebridge-care-management", "carebridge-monitoring", "carebridge-coordination"],
            "keycloak-synthetic-data-secret",
            "CAREBRIDGE_SYNTHETIC_DATA_CLIENT_SECRET"),
    ];

    /// <summary>
    /// Adds Keycloak, resource <see cref="KeycloakResourceName"/>, and imports the CareBridge realm on every start.
    /// The container keeps no data volume, so the realm always matches the realm file and the current parameter
    /// values. The admin user is Aspire's default (<c>admin</c>, password parameter <c>keycloak-password</c>).
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="realmImportPath">
    /// Path of <c>infra/keycloak/carebridge-realm.json</c>, absolute or relative to the AppHost directory.
    /// </param>
    /// <param name="bffUrl">
    /// The base URL of the BFF as the browser sees it, for example <c>https://localhost:7100</c>. It sets the BFF
    /// client's redirect and post-logout redirect URIs.
    /// </param>
    /// <param name="port">The host port of Keycloak's HTTP endpoint, or <see langword="null"/> to let Aspire assign one.</param>
    /// <returns>Keycloak, the secret parameters and the authority, for the BFF to reference.</returns>
    public static CareBridgeIdentityResources AddCareBridgeKeycloak(
        this IDistributedApplicationBuilder builder,
        string realmImportPath,
        Uri bffUrl,
        int? port = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(realmImportPath);
        ArgumentNullException.ThrowIfNull(bffUrl);
        if (!bffUrl.IsAbsoluteUri)
        {
            throw new ArgumentException("The BFF URL must be absolute, for example https://localhost:7100.", nameof(bffUrl));
        }

        var keycloak = builder.AddKeycloak(KeycloakResourceName, port)
            .WithRealmImport(Path.GetFullPath(realmImportPath, builder.AppHostDirectory))
            .WithEnvironment(BffUrlVariable, bffUrl.GetLeftPart(UriPartial.Path).TrimEnd('/'));

        var bffClientSecret = AddGeneratedSecret(builder, BffClientSecretParameterName);
        keycloak.WithEnvironment(BffClientSecretVariable, bffClientSecret);

        var personaPasswords = new Dictionary<string, IResourceBuilder<ParameterResource>>(StringComparer.Ordinal);
        foreach (var persona in Personas)
        {
            var password = AddGeneratedSecret(builder, persona.PasswordParameterName);
            keycloak.WithEnvironment(persona.PasswordVariable, password);
            personaPasswords.Add(persona.UserName, password);
        }

        var machineClientSecrets = new Dictionary<string, IResourceBuilder<ParameterResource>>(StringComparer.Ordinal);
        foreach (var client in MachineClients)
        {
            var secret = AddGeneratedSecret(builder, client.SecretParameterName);
            keycloak.WithEnvironment(client.SecretVariable, secret);
            machineClientSecrets.Add(client.ClientId, secret);
        }

        var authority = ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/{RealmName}");

        return new CareBridgeIdentityResources(keycloak, authority, bffClientSecret, personaPasswords, machineClientSecrets);
    }

    /// <summary>
    /// Adds the identity provider of the Kubernetes target (#116): the CareBridge realm on a Keycloak outside the
    /// application, which the cluster provides with infra/keycloak/carebridge-realm.json imported (on kind, the CI job
    /// installs it; docs/deployment/kubernetes.md). The BFF and the context APIs reach it at the authority in the parameter
    /// <see cref="CareBridgeKubernetesHostingExtensions.IdentityAuthorityParameterName"/>, and the BFF signs in with the
    /// client secret in the secret parameter <see cref="BffClientSecretParameterName"/>, the same one the realm import
    /// reads. Both are values of the Helm chart; nothing is generated or stored by the AppHost.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <returns>The authority and the BFF's client secret.</returns>
    public static CareBridgeExternalKeycloakResources AddCareBridgeExternalKeycloak(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return new CareBridgeExternalKeycloakResources(
            builder.AddParameter(CareBridgeKubernetesHostingExtensions.IdentityAuthorityParameterName),
            builder.AddParameter(BffClientSecretParameterName, secret: true));
    }

    /// <summary>
    /// Gives a machine client its client credentials for the local realm (#73), as environment variables for the
    /// <see cref="ClientCredentialsSection"/> section: the realm's authority, the client ID, the generated client secret
    /// (a secret parameter, never a value in a tracked file) and <c>AllowHttpMetadata</c>, because Keycloak runs over plain
    /// HTTP locally. The client waits for Keycloak. The context it calls must trust it: <see cref="TrustMachineClient"/>.
    /// </summary>
    /// <typeparam name="TResource">The machine client's resource.</typeparam>
    /// <param name="client">The machine client, for example the device simulator.</param>
    /// <param name="identity">The identity resources from <see cref="AddCareBridgeKeycloak"/>.</param>
    /// <param name="clientId">The client ID; one of <see cref="MachineClients"/>.</param>
    /// <returns>The same resource builder.</returns>
    /// <exception cref="ArgumentException">The client is not a machine client of the realm.</exception>
    public static IResourceBuilder<TResource> WithCareBridgeClientCredentials<TResource>(
        this IResourceBuilder<TResource> client,
        CareBridgeIdentityResources identity,
        string clientId)
        where TResource : IResourceWithEnvironment, IResourceWithWaitSupport
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(identity);
        var account = FindMachineClient(clientId);

        return client
            .WithEnvironment($"{ClientCredentialsSection}__Authority", identity.Authority)
            .WithEnvironment($"{ClientCredentialsSection}__ClientId", account.ClientId)
            .WithEnvironment($"{ClientCredentialsSection}__ClientSecret", identity.MachineClientSecrets[account.ClientId])
            .WithEnvironment($"{ClientCredentialsSection}__AllowHttpMetadata", "true")
            .WaitFor(identity.Keycloak);
    }

    /// <summary>
    /// Makes a context API accept a machine client's own client credentials tokens besides the BFF's user tokens
    /// (<c>CareBridge:Security:MachineClients</c>, #73). The security building block then checks that such a token carries
    /// application roles only. The client must be one of <see cref="MachineClients"/> and the context's audience one of its
    /// audiences.
    /// </summary>
    /// <param name="context">The context's resources.</param>
    /// <param name="clientId">The client ID; one of <see cref="MachineClients"/>.</param>
    /// <returns>The same context resources.</returns>
    /// <exception cref="ArgumentException">The client is not a machine client of the realm, or not one for this context.</exception>
    public static CareBridgeContextResources TrustMachineClient(this CareBridgeContextResources context, string clientId)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Api.TrustMachineClient(context.Api.Resource.Name, clientId);
        return context;
    }

    /// <summary>
    /// Makes a context API accept a machine client's own client credentials tokens besides the BFF's user tokens
    /// (<c>CareBridge:Security:MachineClients</c>, #73). See <see cref="TrustMachineClient(CareBridgeContextResources, string)"/>.
    /// </summary>
    /// <typeparam name="TResource">The context API's resource.</typeparam>
    /// <param name="api">The context API.</param>
    /// <param name="contextName">The context name in kebab case, for example <c>monitoring</c>.</param>
    /// <param name="clientId">The client ID; one of <see cref="MachineClients"/>.</param>
    /// <returns>The same resource builder.</returns>
    /// <exception cref="ArgumentException">The client is not a machine client of the realm, or not one for this context.</exception>
    public static IResourceBuilder<TResource> TrustMachineClient<TResource>(this IResourceBuilder<TResource> api, string contextName, string clientId)
        where TResource : IResourceWithEnvironment
    {
        ArgumentNullException.ThrowIfNull(api);
        var account = FindMachineClient(clientId);
        var audience = AudienceFor(contextName);
        if (!account.Audiences.Contains(audience, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                $"The realm issues tokens of '{account.ClientId}' for {string.Join(", ", account.Audiences.Select(a => $"'{a}'"))} only, "
                + $"so '{contextName}' ({audience}) would never receive one.",
                nameof(clientId));
        }

        return api.WithEnvironment($"{SecuritySection}__MachineClients__{MachineClientIndex(audience, account.ClientId)}", account.ClientId);
    }

    /// <summary>
    /// The index of a machine client in a context's <c>CareBridge:Security:MachineClients</c> list: its position among the
    /// <see cref="MachineClients"/> that may call the context, so two trusted clients never take the same index, whichever
    /// is trusted first, locally or in Azure.
    /// </summary>
    /// <param name="audience">The context's audience.</param>
    /// <param name="clientId">The client ID.</param>
    /// <returns>The index.</returns>
    public static int MachineClientIndex(string audience, string clientId) =>
        MachineClients
            .Where(client => client.Audiences.Contains(audience, StringComparer.Ordinal))
            .Select((client, index) => (client.ClientId, index))
            .First(entry => string.Equals(entry.ClientId, clientId, StringComparison.Ordinal))
            .index;

    /// <summary>Finds a machine client of the realm.</summary>
    /// <param name="clientId">The client ID.</param>
    /// <returns>The client.</returns>
    /// <exception cref="ArgumentException">It is not one of <see cref="MachineClients"/>.</exception>
    internal static CareBridgeMachineClientAccount FindMachineClient(string clientId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        return MachineClients.FirstOrDefault(client => string.Equals(client.ClientId, clientId, StringComparison.Ordinal))
            ?? throw new ArgumentException(
                $"'{clientId}' is not a machine client of the CareBridge realm. Add it to infra/keycloak/carebridge-realm.json and to "
                + $"{nameof(CareBridgeIdentityHostingExtensions)}.{nameof(MachineClients)}.",
                nameof(clientId));
    }

    /// <summary>
    /// Makes a bounded context's API trust the identity provider of the current mode (ADR-018 §3, #50, #203): the local
    /// realm in run mode (<see cref="AddCareBridgeKeycloak"/>), Entra External ID when published
    /// (<see cref="CareBridgeEntraExternalIdHostingExtensions.AddCareBridgeEntraExternalId"/>). Either way the API accepts
    /// only tokens issued to the BFF for the context's own audience, <c>carebridge-{name}</c> locally and that API app
    /// registration's client ID in Azure, where name is the context name given to <c>AddCareBridgeContext</c>.
    /// </summary>
    /// <example>
    /// <code>
    /// ICareBridgeIdentityProvider identity = builder.ExecutionContext.IsRunMode
    ///     ? builder.AddCareBridgeKeycloak("../../../infra/keycloak/carebridge-realm.json", options.BffUrl)
    ///     : builder.AddCareBridgeEntraExternalId();
    /// builder.AddCareBridgeContext("care-management", apiProjectPath, migratorProjectPath, postgres)
    ///     .WithCareBridgeIdentity(identity);   // carebridge-care-management, or parameter care-management-api-client-id
    /// </code>
    /// </example>
    /// <param name="context">The context's resources.</param>
    /// <param name="identity">The identity provider: Keycloak's or Entra External ID's resources.</param>
    /// <returns>The same context resources.</returns>
    /// <exception cref="ArgumentException">The context's audience is not one of the realm's <see cref="Audiences"/>.</exception>
    public static CareBridgeContextResources WithCareBridgeIdentity(this CareBridgeContextResources context, ICareBridgeIdentityProvider identity)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(identity);

        identity.ConfigureContextApi(context.Api, context.Api.Resource.Name);
        return context;
    }

    /// <summary>
    /// Passes the trust configuration of the security building block to a v2 service, as environment variables for the
    /// <c>CareBridge:Security</c> section: the realm's authority, the context audience and the BFF as the only authorized
    /// party. None of it is secret. Keycloak runs locally over plain HTTP, so HTTP metadata is allowed explicitly
    /// (<c>AllowHttpMetadata</c>); a deployment to Azure sets an HTTPS authority instead. The service waits for Keycloak.
    /// </summary>
    /// <typeparam name="TResource">The service resource.</typeparam>
    /// <param name="service">The service, for example a context API.</param>
    /// <param name="identity">The identity resources from <see cref="AddCareBridgeKeycloak"/>.</param>
    /// <param name="audience">The context audience; one of <see cref="Audiences"/>.</param>
    /// <returns>The same resource builder.</returns>
    /// <exception cref="ArgumentException">The audience is not one of the realm's <see cref="Audiences"/>.</exception>
    public static IResourceBuilder<TResource> WithCareBridgeIdentity<TResource>(
        this IResourceBuilder<TResource> service,
        CareBridgeIdentityResources identity,
        string audience)
        where TResource : IResourceWithEnvironment, IResourceWithWaitSupport
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(identity);
        EnsureKnownAudience(audience);

        return service
            .WithEnvironment($"{SecuritySection}__Authority", identity.Authority)
            .WithEnvironment($"{SecuritySection}__Audience", audience)
            .WithEnvironment($"{SecuritySection}__AuthorizedParty", BffClientId)
            .WithEnvironment($"{SecuritySection}__AllowHttpMetadata", "true")
            .WaitFor(identity.Keycloak);
    }

    /// <summary>
    /// Throws unless <paramref name="audience"/> is one of the realm's <see cref="Audiences"/>: no token could ever be
    /// issued for another one, locally (no realm client) or in Azure (<c>setup-entra.ps1</c> registers an API for each
    /// bearer-only client of the realm file and for nothing else).
    /// </summary>
    /// <param name="audience">The context audience.</param>
    /// <exception cref="ArgumentException">The audience is not one of <see cref="Audiences"/>.</exception>
    internal static void EnsureKnownAudience(string audience)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);
        if (!Audiences.Contains(audience, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                $"'{audience}' is not an audience of the CareBridge realm, so no token could ever be issued for it. Add a client "
                + $"and a client scope with an audience mapper for it to infra/keycloak/carebridge-realm.json, and add it to "
                + $"{nameof(CareBridgeIdentityHostingExtensions)}.{nameof(Audiences)}. Known audiences: {string.Join(", ", Audiences)}.",
                nameof(audience));
        }
    }

    /// <summary>Gets the audience of a context: <c>carebridge-{name}</c>, for example <c>carebridge-care-management</c>.</summary>
    /// <param name="contextName">The context name in kebab case.</param>
    /// <returns>The audience.</returns>
    public static string AudienceFor(string contextName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contextName);
        return $"carebridge-{contextName}";
    }

    // Letters and digits only: the value is substituted into the JSON realm file as is, so a quote or backslash
    // would break it. 24 characters from 56 give about 139 bits of entropy. Persisted in the AppHost's user secrets,
    // so a value stays the same across runs.
    private static IResourceBuilder<ParameterResource> AddGeneratedSecret(IDistributedApplicationBuilder builder, string name) =>
        builder.AddParameter(name, new GenerateParameterDefault { MinLength = 24, Special = false }, secret: true, persist: true);
}

/// <summary>A demo persona account in the CareBridge realm.</summary>
/// <param name="UserName">The Keycloak user name, for example <c>dr.lee</c>.</param>
/// <param name="PasswordParameterName">The secret parameter that holds the password, for example <c>keycloak-dr-lee-password</c>.</param>
/// <param name="PasswordVariable">The environment variable the realm file reads the password from.</param>
public sealed record CareBridgePersonaAccount(string UserName, string PasswordParameterName, string PasswordVariable);

/// <summary>A machine client of the CareBridge realm (#73, #99): a confidential client with a service account.</summary>
/// <param name="ClientId">The client ID, for example <c>carebridge-device-simulator</c>.</param>
/// <param name="Audiences">
/// The context audiences its tokens are for, for example <c>carebridge-monitoring</c>: a default client scope of a client
/// with one audience, optional client scopes it requests one at a time for a client with several.
/// </param>
/// <param name="SecretParameterName">The secret parameter that holds the client secret, for example <c>keycloak-device-simulator-secret</c>.</param>
/// <param name="SecretVariable">The environment variable the realm file reads the client secret from.</param>
public sealed record CareBridgeMachineClientAccount(string ClientId, IReadOnlyList<string> Audiences, string SecretParameterName, string SecretVariable);

/// <summary>
/// The identity provider the v2 context APIs trust (ADR-018 §2): Keycloak in run mode
/// (<see cref="CareBridgeIdentityResources"/>), Microsoft Entra External ID when published
/// (<see cref="CareBridgeEntraExternalIdResources"/>). A context trusts it with one call,
/// <see cref="CareBridgeIdentityHostingExtensions.WithCareBridgeIdentity(CareBridgeContextResources, ICareBridgeIdentityProvider)"/>.
/// </summary>
public interface ICareBridgeIdentityProvider
{
    /// <summary>
    /// Passes the trust configuration of the security building block (section <c>CareBridge:Security</c>: authority,
    /// optional issuer, audience, authorized party, whether HTTP metadata is allowed) to a context API.
    /// </summary>
    /// <typeparam name="TResource">The service resource.</typeparam>
    /// <param name="service">The context API.</param>
    /// <param name="contextName">The context name in kebab case, for example <c>care-management</c>.</param>
    /// <returns>The same resource builder.</returns>
    IResourceBuilder<TResource> ConfigureContextApi<TResource>(IResourceBuilder<TResource> service, string contextName)
        where TResource : IResourceWithEnvironment, IResourceWithWaitSupport;
}

/// <summary>
/// The identity provider of the Kubernetes target (#116), added by
/// <see cref="CareBridgeIdentityHostingExtensions.AddCareBridgeExternalKeycloak"/>: the CareBridge realm on a Keycloak that
/// the cluster provides.
/// </summary>
/// <param name="Authority">The realm's authority as the pods reach it, parameter <c>keycloak-authority</c>.</param>
/// <param name="BffClientSecret">The client secret of <see cref="CareBridgeIdentityHostingExtensions.BffClientId"/>, secret parameter <c>keycloak-bff-secret</c>.</param>
public sealed record CareBridgeExternalKeycloakResources(
    IResourceBuilder<ParameterResource> Authority,
    IResourceBuilder<ParameterResource> BffClientSecret) : ICareBridgeIdentityProvider
{
    /// <summary>
    /// Makes a context API trust the realm for the audience <c>carebridge-{context}</c>: the authority (the issuer comes
    /// from its discovery document, so the browser-facing host name Keycloak puts in <c>iss</c> is accepted), the audience,
    /// the BFF as the only authorized party, and HTTP metadata, because the cluster's Keycloak listens on plain HTTP.
    /// </summary>
    /// <typeparam name="TResource">The service resource.</typeparam>
    /// <param name="service">The context API.</param>
    /// <param name="contextName">The context name in kebab case.</param>
    /// <returns>The same resource builder.</returns>
    public IResourceBuilder<TResource> ConfigureContextApi<TResource>(IResourceBuilder<TResource> service, string contextName)
        where TResource : IResourceWithEnvironment, IResourceWithWaitSupport
    {
        ArgumentNullException.ThrowIfNull(service);
        var audience = CareBridgeIdentityHostingExtensions.AudienceFor(contextName);
        CareBridgeIdentityHostingExtensions.EnsureKnownAudience(audience);
        const string section = CareBridgeIdentityHostingExtensions.SecuritySection;

        return service
            .WithEnvironment($"{section}__Authority", Authority)
            .WithEnvironment($"{section}__Audience", audience)
            .WithEnvironment($"{section}__AuthorizedParty", CareBridgeIdentityHostingExtensions.BffClientId)
            .WithEnvironment($"{section}__AllowHttpMetadata", "true");
    }
}

/// <summary>The identity resources added by <see cref="CareBridgeIdentityHostingExtensions.AddCareBridgeKeycloak"/>.</summary>
/// <param name="Keycloak">The Keycloak container.</param>
/// <param name="Authority">The OIDC authority (issuer) of the realm: <c>{keycloak http endpoint}/realms/carebridge</c>.</param>
/// <param name="BffClientSecret">The client secret of <see cref="CareBridgeIdentityHostingExtensions.BffClientId"/>.</param>
/// <param name="PersonaPasswords">The persona passwords, by user name.</param>
/// <param name="MachineClientSecrets">The client secrets of the machine clients, by client ID (#73).</param>
public sealed record CareBridgeIdentityResources(
    IResourceBuilder<KeycloakResource> Keycloak,
    ReferenceExpression Authority,
    IResourceBuilder<ParameterResource> BffClientSecret,
    IReadOnlyDictionary<string, IResourceBuilder<ParameterResource>> PersonaPasswords,
    IReadOnlyDictionary<string, IResourceBuilder<ParameterResource>> MachineClientSecrets) : ICareBridgeIdentityProvider
{
    /// <summary>
    /// Makes a context API trust the realm for the audience <c>carebridge-{context}</c>
    /// (<see cref="CareBridgeIdentityHostingExtensions.WithCareBridgeIdentity{TResource}(IResourceBuilder{TResource}, CareBridgeIdentityResources, string)"/>).
    /// </summary>
    /// <typeparam name="TResource">The service resource.</typeparam>
    /// <param name="service">The context API.</param>
    /// <param name="contextName">The context name in kebab case.</param>
    /// <returns>The same resource builder.</returns>
    public IResourceBuilder<TResource> ConfigureContextApi<TResource>(IResourceBuilder<TResource> service, string contextName)
        where TResource : IResourceWithEnvironment, IResourceWithWaitSupport =>
        service.WithCareBridgeIdentity(this, CareBridgeIdentityHostingExtensions.AudienceFor(contextName));
}
