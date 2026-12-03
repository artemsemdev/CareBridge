using System.Security.Cryptography;
using System.Text;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Security.Authentication;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace BuildingBlocks.Security.Tests.Infrastructure;

/// <summary>
/// A synthetic Microsoft Entra External ID tenant, as <c>infra/entra/setup-entra.ps1</c> configures it and the AppHost
/// passes it to a context API in publish mode (#203): the authority under the tenant's subdomain, the issuer under the
/// tenant ID, the care-management API's client ID as the audience and the BFF's client ID as the authorized party. It
/// mints v2 access tokens of the shape Entra issues to the BFF for an API scope, signed with a
/// <see cref="TestTokenIssuer"/>'s in-memory key. Every ID is made up.
/// </summary>
internal static class EntraTestTenant
{
    /// <summary>The external tenant's ID.</summary>
    public const string TenantId = "11111111-1111-4111-8111-111111111111";

    /// <summary>Another external tenant: its tokens are signed with the same key here, but must still be refused.</summary>
    public const string OtherTenantId = "99999999-9999-4999-8999-999999999999";

    /// <summary>The application (client) ID of the BFF's app registration: the only accepted <c>azp</c>.</summary>
    public const string BffClientId = "22222222-2222-4222-8222-222222222222";

    /// <summary>The application (client) ID of the care-management API's app registration: the accepted <c>aud</c>.</summary>
    public const string ApiClientId = "33333333-3333-4333-8333-333333333333";

    /// <summary>The client ID of another context's API (for example monitoring): a token for it must not be replayed here.</summary>
    public const string OtherApiClientId = "44444444-4444-4444-8444-444444444444";

    /// <summary>The tenant's initial subdomain, <c>{subdomain}.onmicrosoft.com</c>.</summary>
    public const string Subdomain = "carebridgetest";

    /// <summary>The delegated scope every API exposes.</summary>
    public const string Scope = "access_as_user";

    /// <summary>
    /// The authority: where the discovery document is published, <c>https://{subdomain}.ciamlogin.com/{tenant ID}/v2.0</c>,
    /// the value <c>setup-entra.ps1</c> prints as <c>CAREBRIDGE_BFF_OIDC_AUTHORITY</c> (AppHost parameter
    /// <c>bff-oidc-authority</c>).
    /// </summary>
    public static string Authority => $"https://{Subdomain}.ciamlogin.com/{TenantId}/v2.0";

    /// <summary>The issuer of every token of the tenant: <c>https://{tenant ID}.ciamlogin.com/{tenant ID}/v2.0</c>.</summary>
    public static string Issuer => IssuerOf(TenantId);

    /// <summary>The v1-style identifier URI of the care-management API; v2 tokens carry the client ID in <c>aud</c> instead.</summary>
    public static string ApiIdentifierUri => $"api://{TenantId}/carebridge-care-management";

    /// <summary>Gets the issuer of a tenant.</summary>
    /// <param name="tenantId">The tenant ID.</param>
    /// <returns><c>https://{tenant ID}.ciamlogin.com/{tenant ID}/v2.0</c>.</returns>
    public static string IssuerOf(string tenantId) => $"https://{tenantId}.ciamlogin.com/{tenantId}/v2.0";

    /// <summary>
    /// Configures a service as the AppHost does in publish mode (<c>CareBridge:Security</c>: authority, issuer, audience,
    /// authorized party, no HTTP metadata), and hands the JwtBearer handler the discovery document instead of downloading
    /// it: <paramref name="metadataIssuer"/> and the signing key of <paramref name="keys"/>.
    /// </summary>
    /// <param name="builder">The web host builder.</param>
    /// <param name="keys">The test issuer whose key signs the tokens.</param>
    /// <param name="metadataIssuer">The issuer the discovery document names; Entra names <see cref="Issuer"/>.</param>
    public static void Trust(IWebHostBuilder builder, TestTokenIssuer keys, string? metadataIssuer = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(keys);

        const string section = CareBridgeSecurityOptions.SectionName;
        builder.UseSetting($"{section}:{nameof(CareBridgeSecurityOptions.Authority)}", Authority);
        builder.UseSetting($"{section}:{nameof(CareBridgeSecurityOptions.Issuer)}", Issuer);
        builder.UseSetting($"{section}:{nameof(CareBridgeSecurityOptions.Audience)}", ApiClientId);
        builder.UseSetting($"{section}:{nameof(CareBridgeSecurityOptions.AuthorizedParty)}", BffClientId);
        builder.UseSetting($"{section}:{nameof(CareBridgeSecurityOptions.AllowHttpMetadata)}", "false");

        builder.ConfigureServices(services => services.Configure<JwtBearerOptions>(
            JwtBearerDefaults.AuthenticationScheme,
            options =>
            {
                var configuration = new OpenIdConnectConfiguration { Issuer = metadataIssuer ?? Issuer };
                configuration.SigningKeys.Add(keys.SigningKey);
                options.Configuration = configuration;
            }));
    }

    /// <summary>
    /// Creates a v2 access token as Entra External ID issues it to the BFF for the care-management API's scope: the
    /// API's client ID in <c>aud</c>, the BFF's in <c>azp</c>, the user's app roles on the API in <c>roles</c>, the
    /// delegated scope in <c>scp</c>, a pairwise <c>sub</c> and the directory object ID in <c>oid</c>.
    /// </summary>
    /// <param name="keys">The test issuer whose key signs the token.</param>
    /// <param name="persona">The persona.</param>
    /// <param name="audience">The <c>aud</c> claim.</param>
    /// <param name="authorizedParty">The <c>azp</c> claim; <see langword="null"/> leaves it out.</param>
    /// <param name="issuer">The <c>iss</c> claim.</param>
    /// <param name="roles">The <c>roles</c> claim; defaults to the persona's role, and an empty list leaves it out, as Entra does.</param>
    /// <returns>The compact JWT.</returns>
    public static string CreateAccessToken(
        TestTokenIssuer keys,
        Persona persona,
        string audience = ApiClientId,
        string? authorizedParty = BffClientId,
        string? issuer = null,
        IReadOnlyList<string>? roles = null)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(persona);

        var now = keys.TimeProvider.GetUtcNow();
        var objectId = StableGuid($"oid:{persona.Subject}");
        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["aio"] = "synthetic-aio",
            ["azpacr"] = "1",
            [CareBridgeClaimTypes.Name] = persona.DisplayName,
            ["oid"] = objectId,
            ["preferred_username"] = persona.Email,
            ["rh"] = "synthetic-rh",
            ["scp"] = Scope,
            ["sid"] = StableGuid($"sid:{persona.Subject}"),
            // Pairwise: the same user has another sub in every application.
            [CareBridgeClaimTypes.Subject] = PairwiseSubject(objectId, audience),
            ["tid"] = TenantId,
            ["uti"] = "synthetic-uti",
            ["ver"] = "2.0",
        };
        var granted = roles ?? [persona.Role];
        if (granted.Count > 0)
        {
            // An array even with one role, as Entra emits app roles.
            claims[CareBridgeClaimTypes.Roles] = granted.ToArray();
        }

        if (authorizedParty is not null)
        {
            claims[CareBridgeClaimTypes.AuthorizedParty] = authorizedParty;
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer ?? Issuer,
            Audience = audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = now.AddMinutes(60).UtcDateTime,
            Claims = claims,
            TokenType = "JWT",
            SigningCredentials = new SigningCredentials(keys.SigningKey, SecurityAlgorithms.RsaSha256),
        };

        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
    }

    /// <summary>The pairwise subject Entra would give the user in the application <paramref name="audience"/>.</summary>
    /// <param name="objectId">The user's object ID.</param>
    /// <param name="audience">The application's client ID.</param>
    /// <returns>A stable, URL-safe, made-up subject.</returns>
    public static string PairwiseSubject(string objectId, string audience) =>
        Base64UrlEncoder.Encode(SHA256.HashData(Encoding.UTF8.GetBytes($"{objectId}:{audience}")))[..43];

    private static string StableGuid(string name) =>
        new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(name))[..16]).ToString();
}
