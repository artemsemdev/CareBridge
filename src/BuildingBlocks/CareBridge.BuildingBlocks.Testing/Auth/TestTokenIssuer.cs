using System.Security.Claims;
using System.Security.Cryptography;
using CareBridge.BuildingBlocks.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace CareBridge.BuildingBlocks.Testing.Auth;

/// <summary>
/// Mints real, signed JWTs for personas with a signing key generated at test start-up, shaped like the access tokens
/// Keycloak issues to the BFF after token exchange (#48): <c>sub</c>, <c>name</c>, <c>email</c>, a <c>roles</c> array,
/// <c>azp=carebridge-bff</c> and the context audience. The real <c>JwtBearer</c> handler validates them (ADR-018 §5:
/// "minted by a test signing key that the real JwtBearer handler validates"). The key exists only in memory.
/// </summary>
/// <remarks>
/// For a service that uses <c>AddCareBridgeSecurity</c>, wire it with
/// <see cref="TestSecurityWebHostBuilderExtensions.UseCareBridgeTestTokens"/>, which leaves the service's own validation
/// rules untouched and only replaces where the signing keys come from. <see cref="ConfigureJwtBearer"/> configures a bare
/// <c>JwtBearer</c> handler instead, for tests of the harness itself.
/// </remarks>
/// <example>
/// <code>
/// var issuer = new TestTokenIssuer();
/// // in WebApplicationFactory.ConfigureWebHost:
/// builder.UseCareBridgeTestTokens(issuer, "carebridge-care-management");
/// // in the test:
/// client.DefaultRequestHeaders.Authorization = new("Bearer", issuer.CreateToken(Personas.Cora, "carebridge-care-management"));
/// </code>
/// </example>
public sealed class TestTokenIssuer : IDisposable
{
    /// <summary>The issuer (<c>iss</c>) of every token.</summary>
    public const string DefaultIssuer = "https://identity.carebridge.test/realms/carebridge";

    /// <summary>
    /// The authorized party (<c>azp</c>): the BFF client (ADR-018 §3), <c>CareBridgeIdentityHostingExtensions.BffClientId</c>
    /// in the AppHost and the realm file.
    /// </summary>
    public const string DefaultAuthorizedParty = "carebridge-bff";

    private readonly RSA _rsa;
    private readonly JsonWebTokenHandler _handler = new() { SetDefaultTimesOnTokenCreation = false };

    /// <summary>Initializes a new instance of the <see cref="TestTokenIssuer"/> class with a new 2048-bit RSA key.</summary>
    /// <param name="timeProvider">The clock for <c>iat</c>, <c>nbf</c> and <c>exp</c>; defaults to the system clock.</param>
    public TestTokenIssuer(TimeProvider? timeProvider = null)
    {
        _rsa = RSA.Create(2048);
        TimeProvider = timeProvider ?? TimeProvider.System;
        SigningKey = new RsaSecurityKey(_rsa) { KeyId = $"test-{Guid.NewGuid():N}" };
    }

    /// <summary>Gets the generated signing key.</summary>
    public SecurityKey SigningKey { get; }

    /// <summary>Gets the clock the token times come from.</summary>
    public TimeProvider TimeProvider { get; }

    /// <summary>Creates a signed token for a persona.</summary>
    /// <param name="persona">The persona.</param>
    /// <param name="audience">The context audience, for example <c>carebridge-monitoring</c>.</param>
    /// <param name="lifetime">How long the token is valid. The default is 5 minutes; a negative value makes an expired token.</param>
    /// <param name="issuer">The issuer, to test a wrong-issuer token. Defaults to <see cref="DefaultIssuer"/>.</param>
    /// <param name="authorizedParty">The <c>azp</c> claim; <see langword="null"/> leaves it out.</param>
    /// <param name="algorithm">
    /// The signing algorithm: <c>RS256</c> (the default and the only one services accept), another RSA algorithm such as
    /// <c>RS512</c> or <c>PS256</c> with the same key, <c>HS256</c> keyed with the public key's modulus (the algorithm
    /// confusion attack), or <c>none</c> for an unsigned token.
    /// </param>
    /// <param name="notBefore">The <c>nbf</c> time, to test a token that is not valid yet. Defaults to now.</param>
    /// <returns>The compact JWT.</returns>
    public string CreateToken(
        Persona persona,
        string audience,
        TimeSpan? lifetime = null,
        string issuer = DefaultIssuer,
        string? authorizedParty = DefaultAuthorizedParty,
        string algorithm = SecurityAlgorithms.RsaSha256,
        DateTimeOffset? notBefore = null)
    {
        ArgumentNullException.ThrowIfNull(persona);
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);
        ArgumentException.ThrowIfNullOrWhiteSpace(algorithm);

        var now = TimeProvider.GetUtcNow();
        var expires = (notBefore ?? now) + (lifetime ?? TimeSpan.FromMinutes(5));
        var validFrom = notBefore ?? (expires < now ? expires.AddMinutes(-5) : now);

        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [CareBridgeClaimTypes.Subject] = persona.Subject,
            [CareBridgeClaimTypes.Name] = persona.DisplayName,
            ["email"] = persona.Email,
            // Keycloak's roles mapper is multivalued, so the claim is an array even with one role.
            [CareBridgeClaimTypes.Roles] = new[] { persona.Role },
            ["typ"] = "Bearer",
            ["jti"] = Guid.NewGuid().ToString(),
        };
        if (authorizedParty is not null)
        {
            claims[CareBridgeClaimTypes.AuthorizedParty] = authorizedParty;
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = validFrom.UtcDateTime,
            NotBefore = validFrom.UtcDateTime,
            Expires = expires.UtcDateTime,
            Claims = claims,
            SigningCredentials = CreateSigningCredentials(algorithm),
        };

        return _handler.CreateToken(descriptor);
    }

    /// <summary>
    /// Creates a signed client credentials token for a machine client, shaped like the one Keycloak issues to the device
    /// simulator (#73): <c>sub</c> (the service account), <c>azp</c> (the client ID), a <c>roles</c> array and the audience;
    /// no <c>name</c> or <c>email</c>, because no person signed in.
    /// </summary>
    /// <param name="client">The machine client.</param>
    /// <param name="audience">The audience; defaults to the client's own <see cref="MachineClient.Audience"/>.</param>
    /// <param name="roles">The roles; defaults to the client's application role. An empty list makes a token without roles.</param>
    /// <param name="authorizedParty">The <c>azp</c> claim; defaults to the client ID.</param>
    /// <returns>The compact JWT.</returns>
    public string CreateToken(MachineClient client, string? audience = null, IReadOnlyList<string>? roles = null, string? authorizedParty = null)
    {
        ArgumentNullException.ThrowIfNull(client);

        var now = TimeProvider.GetUtcNow();
        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [CareBridgeClaimTypes.Subject] = client.Subject,
            [CareBridgeClaimTypes.AuthorizedParty] = authorizedParty ?? client.ClientId,
            [CareBridgeClaimTypes.Roles] = (roles ?? [client.Role]).ToArray(),
            ["typ"] = "Bearer",
            ["jti"] = Guid.NewGuid().ToString(),
        };

        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = DefaultIssuer,
            Audience = audience ?? client.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = now.AddMinutes(5).UtcDateTime,
            Claims = claims,
            SigningCredentials = CreateSigningCredentials(SecurityAlgorithms.RsaSha256),
        });
    }

    /// <summary>Creates a token that the services must reject, for the token-validation tests (ADR-018 §5).</summary>
    /// <param name="kind">What is wrong with the token.</param>
    /// <param name="persona">The persona.</param>
    /// <param name="audience">The audience the service accepts; the token uses it unless <paramref name="kind"/> is about the audience.</param>
    /// <returns>The compact JWT.</returns>
    public string CreateInvalidToken(InvalidTokenKind kind, Persona persona, string audience)
    {
        ArgumentNullException.ThrowIfNull(persona);
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);

        return kind switch
        {
            InvalidTokenKind.AnotherContextsAudience => CreateToken(persona, OtherContextAudience(audience)),
            InvalidTokenKind.WrongIssuer => CreateToken(persona, audience, issuer: "https://attacker.example.com/realms/carebridge"),
            InvalidTokenKind.Expired => CreateToken(persona, audience, lifetime: TimeSpan.FromMinutes(-10)),
            InvalidTokenKind.NotYetValid => CreateToken(persona, audience, notBefore: TimeProvider.GetUtcNow().AddMinutes(10)),
            InvalidTokenKind.MissingAuthorizedParty => CreateToken(persona, audience, authorizedParty: null),
            InvalidTokenKind.WrongAuthorizedParty => CreateToken(persona, audience, authorizedParty: "carebridge-some-other-client"),
            InvalidTokenKind.UnexpectedRsaAlgorithm => CreateToken(persona, audience, algorithm: SecurityAlgorithms.RsaSha512),
            InvalidTokenKind.SymmetricAlgorithm => CreateToken(persona, audience, algorithm: SecurityAlgorithms.HmacSha256),
            InvalidTokenKind.NoSignature => CreateToken(persona, audience, algorithm: SecurityAlgorithms.None),
            InvalidTokenKind.UnknownSigningKey => CreateTokenWithAnotherKey(persona, audience),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown invalid token kind."),
        };
    }

    /// <summary>
    /// Creates the OpenID Connect configuration a discovery document would give: this issuer and its signing key. The
    /// <c>JwtBearer</c> handler takes the issuer and the keys from it instead of downloading them.
    /// </summary>
    /// <returns>The configuration.</returns>
    public OpenIdConnectConfiguration CreateOpenIdConfiguration()
    {
        var configuration = new OpenIdConnectConfiguration { Issuer = DefaultIssuer };
        configuration.SigningKeys.Add(SigningKey);
        return configuration;
    }

    /// <summary>Creates the validation parameters that accept this issuer's tokens for one audience.</summary>
    /// <param name="audience">The expected audience.</param>
    /// <returns>Parameters that check signature, issuer, audience and lifetime, with <c>name</c> and <c>roles</c> claim types.</returns>
    public TokenValidationParameters CreateValidationParameters(string audience) => new()
    {
        ValidIssuer = DefaultIssuer,
        ValidAudience = audience,
        IssuerSigningKey = SigningKey,
        ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
        NameClaimType = CareBridgeClaimTypes.Name,
        RoleClaimType = CareBridgeClaimTypes.Roles,
        ClockSkew = TimeSpan.Zero,
        LifetimeValidator = (notBefore, expires, _, _) =>
        {
            var now = TimeProvider.GetUtcNow().UtcDateTime;
            return (notBefore is null || notBefore <= now) && expires is not null && now < expires;
        },
    };

    /// <summary>
    /// Points a bare <see cref="JwtBearerOptions"/> at this issuer: no metadata download, this key, this issuer, the given
    /// audience, and the claim names the services read (<c>MapInboundClaims = false</c>). For a service that uses
    /// <c>AddCareBridgeSecurity</c>, use <see cref="TestSecurityWebHostBuilderExtensions.UseCareBridgeTestTokens"/>.
    /// </summary>
    /// <param name="options">The options of the real <c>JwtBearer</c> handler.</param>
    /// <param name="audience">The expected audience.</param>
    public void ConfigureJwtBearer(JwtBearerOptions options, string audience)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.Authority = null;
        options.MetadataAddress = string.Empty;
        options.Configuration = CreateOpenIdConfiguration();
        options.MapInboundClaims = false;
        options.TokenValidationParameters = CreateValidationParameters(audience);
    }

    /// <inheritdoc />
    public void Dispose() => _rsa.Dispose();

    /// <summary>Another context's audience: a token the BFF obtained for that context, replayed here.</summary>
    private static string OtherContextAudience(string audience) =>
        audience == "carebridge-audit" ? "carebridge-insights" : "carebridge-audit";

    private SigningCredentials? CreateSigningCredentials(string algorithm)
    {
        if (algorithm == SecurityAlgorithms.None)
        {
            return null;
        }

        if (algorithm is SecurityAlgorithms.HmacSha256 or SecurityAlgorithms.HmacSha384 or SecurityAlgorithms.HmacSha512)
        {
            // The classic confusion attack: an HMAC keyed with material the verifier holds anyway, the RSA public key.
            var modulus = _rsa.ExportParameters(includePrivateParameters: false).Modulus!;
            return new SigningCredentials(new SymmetricSecurityKey(modulus) { KeyId = ((RsaSecurityKey)SigningKey).KeyId }, algorithm);
        }

        return new SigningCredentials(SigningKey, algorithm);
    }

    private string CreateTokenWithAnotherKey(Persona persona, string audience)
    {
        using var other = new TestTokenIssuer(TimeProvider);
        return other.CreateToken(persona, audience);
    }
}

/// <summary>The ways a token must fail validation in every service (ADR-018 §5); each gets a <c>401</c>.</summary>
public enum InvalidTokenKind
{
    /// <summary>A valid token for another context's audience, replayed against this one.</summary>
    AnotherContextsAudience,

    /// <summary>Signed with the trusted key, but <c>iss</c> names another issuer.</summary>
    WrongIssuer,

    /// <summary><c>exp</c> passed ten minutes ago, beyond any clock skew.</summary>
    Expired,

    /// <summary><c>nbf</c> is ten minutes in the future, beyond any clock skew.</summary>
    NotYetValid,

    /// <summary>No <c>azp</c> claim.</summary>
    MissingAuthorizedParty,

    /// <summary>An <c>azp</c> other than the BFF.</summary>
    WrongAuthorizedParty,

    /// <summary>Signed with the trusted RSA key, but with RS512 instead of RS256.</summary>
    UnexpectedRsaAlgorithm,

    /// <summary>HS256 keyed with the RSA public key's modulus (algorithm confusion).</summary>
    SymmetricAlgorithm,

    /// <summary><c>alg: none</c>, no signature.</summary>
    NoSignature,

    /// <summary>Signed with a key the authority does not publish.</summary>
    UnknownSigningKey,
}

/// <summary>Theory data for the token-validation tests.</summary>
public static class InvalidTokens
{
    /// <summary>Gets every <see cref="InvalidTokenKind"/>, one theory row each.</summary>
    public static TheoryData<InvalidTokenKind> AllKinds => [.. Enum.GetValues<InvalidTokenKind>()];
}
