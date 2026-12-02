using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CareBridge.BuildingBlocks.Testing.Auth;

/// <summary>
/// Mints real, signed JWTs for personas with a signing key generated at test start-up, and configures the real
/// <c>JwtBearer</c> handler to validate them (ADR-018 §5: "minted by a test signing key that the real JwtBearer
/// handler validates"). The key exists only in memory and is never written anywhere.
/// </summary>
/// <example>
/// <code>
/// var issuer = new TestTokenIssuer();
/// // in WebApplicationFactory.ConfigureTestServices:
/// services.PostConfigure&lt;JwtBearerOptions&gt;(JwtBearerDefaults.AuthenticationScheme,
///     options => issuer.ConfigureJwtBearer(options, "carebridge-care-management"));
/// // in the test:
/// client.DefaultRequestHeaders.Authorization = new("Bearer", issuer.CreateToken(Personas.Cora, "carebridge-care-management"));
/// </code>
/// </example>
public sealed class TestTokenIssuer : IDisposable
{
    /// <summary>The issuer (<c>iss</c>) of every token.</summary>
    public const string DefaultIssuer = "https://identity.carebridge.test/realms/carebridge";

    /// <summary>The authorized party (<c>azp</c>): the BFF client (ADR-018 §3).</summary>
    public const string DefaultAuthorizedParty = "bff";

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
    /// <returns>The compact JWT.</returns>
    public string CreateToken(Persona persona, string audience, TimeSpan? lifetime = null, string issuer = DefaultIssuer)
    {
        ArgumentNullException.ThrowIfNull(persona);
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);

        var now = TimeProvider.GetUtcNow();
        var expires = now + (lifetime ?? TimeSpan.FromMinutes(5));
        var notBefore = expires < now ? expires.AddMinutes(-5) : now;

        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = notBefore.UtcDateTime,
            NotBefore = notBefore.UtcDateTime,
            Expires = expires.UtcDateTime,
            Subject = new ClaimsIdentity(
            [
                new Claim(CareBridgeClaimTypes.Subject, persona.Subject),
                new Claim(CareBridgeClaimTypes.Name, persona.DisplayName),
                new Claim(CareBridgeClaimTypes.Roles, persona.Role),
                new Claim(CareBridgeClaimTypes.AuthorizedParty, DefaultAuthorizedParty),
            ]),
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256),
        });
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
    /// Points a <see cref="JwtBearerOptions"/> at this issuer: no metadata download, this key, this issuer, the given
    /// audience, and the claim names the services read (<c>MapInboundClaims = false</c>).
    /// </summary>
    /// <param name="options">The options of the real <c>JwtBearer</c> handler.</param>
    /// <param name="audience">The expected audience.</param>
    public void ConfigureJwtBearer(JwtBearerOptions options, string audience)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.Authority = null;
        options.MetadataAddress = string.Empty;
        options.Configuration = new Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfiguration { Issuer = DefaultIssuer };
        options.Configuration.SigningKeys.Add(SigningKey);
        options.MapInboundClaims = false;
        options.TokenValidationParameters = CreateValidationParameters(audience);
    }

    /// <inheritdoc />
    public void Dispose() => _rsa.Dispose();
}
