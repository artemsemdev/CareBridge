using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace CareBridge.Hosting;

/// <summary>
/// AppHost helper for the local identity provider (ADR-018 §2): Keycloak with the CareBridge realm imported from
/// <c>infra/keycloak/carebridge-realm.json</c>. The realm file holds no credential. The persona passwords and the BFF
/// client secret are generated Aspire secret parameters, passed to the container as environment variables and
/// referenced in the realm file as Keycloak <c>${VARIABLE}</c> import placeholders.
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

        var authority = ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/{RealmName}");

        return new CareBridgeIdentityResources(keycloak, authority, bffClientSecret, personaPasswords);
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

/// <summary>The identity resources added by <see cref="CareBridgeIdentityHostingExtensions.AddCareBridgeKeycloak"/>.</summary>
/// <param name="Keycloak">The Keycloak container.</param>
/// <param name="Authority">The OIDC authority (issuer) of the realm: <c>{keycloak http endpoint}/realms/carebridge</c>.</param>
/// <param name="BffClientSecret">The client secret of <see cref="CareBridgeIdentityHostingExtensions.BffClientId"/>.</param>
/// <param name="PersonaPasswords">The persona passwords, by user name.</param>
public sealed record CareBridgeIdentityResources(
    IResourceBuilder<KeycloakResource> Keycloak,
    ReferenceExpression Authority,
    IResourceBuilder<ParameterResource> BffClientSecret,
    IReadOnlyDictionary<string, IResourceBuilder<ParameterResource>> PersonaPasswords);
