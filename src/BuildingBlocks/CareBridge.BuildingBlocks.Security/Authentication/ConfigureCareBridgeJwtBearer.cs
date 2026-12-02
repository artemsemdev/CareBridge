using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CareBridge.BuildingBlocks.Security.Authentication;

/// <summary>
/// Configures the real <c>JwtBearer</c> handler from <see cref="CareBridgeSecurityOptions"/> (ADR-018 §3): signature
/// against the authority's JWKS, <c>iss</c> from its discovery document, the context audience, <c>exp</c> and
/// <c>nbf</c>, RS256 only, and <c>azp</c> equal to the BFF. Claims keep their JWT names (<c>MapInboundClaims = false</c>):
/// <c>name</c> is the name claim and <c>roles</c> the role claim.
/// </summary>
internal sealed class ConfigureCareBridgeJwtBearer(IOptions<CareBridgeSecurityOptions> securityOptions, IHostEnvironment environment)
    : IConfigureNamedOptions<JwtBearerOptions>
{
    /// <summary>The only signing algorithm accepted: Keycloak's and Entra's default. <c>none</c> and HMAC are refused.</summary>
    internal static readonly IReadOnlyList<string> AllowedAlgorithms = [SecurityAlgorithms.RsaSha256];

    public void Configure(string? name, JwtBearerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (name == JwtBearerDefaults.AuthenticationScheme)
        {
            Configure(options);
        }
    }

    public void Configure(JwtBearerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var security = securityOptions.Value;

        options.Authority = security.Authority;
        options.Audience = security.Audience;
        options.RequireHttpsMetadata = !(environment.IsDevelopment() || security.AllowHttpMetadata);
        options.MapInboundClaims = false;
        options.SaveToken = false;
        options.IncludeErrorDetails = environment.IsDevelopment();

        options.TokenValidationParameters = new TokenValidationParameters
        {
            // The issuer and the signing keys come from the authority's discovery document.
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidAudience = security.Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ValidateIssuerSigningKey = true,
            RequireSignedTokens = true,
            ValidAlgorithms = AllowedAlgorithms,
            ClockSkew = security.ClockSkew,
            NameClaimType = CareBridgeClaimTypes.Name,
            RoleClaimType = CareBridgeClaimTypes.Roles,
        };

        options.Events = new AuthorizedPartyJwtBearerEvents(security.AuthorizedParty!);
    }
}

/// <summary>
/// Rejects a token whose <c>azp</c> is missing or is not the BFF (ADR-018 §3). <c>JwtBearer</c> has no built-in check
/// for it, so it runs after the handler has validated everything else.
/// </summary>
/// <param name="authorizedParty">The only accepted <c>azp</c>.</param>
internal sealed class AuthorizedPartyJwtBearerEvents(string authorizedParty) : JwtBearerEvents
{
    public override async Task TokenValidated(TokenValidatedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var parties = context.Principal?.FindAll(CareBridgeClaimTypes.AuthorizedParty).Select(claim => claim.Value).ToList() ?? [];
        if (parties.Count != 1 || !string.Equals(parties[0], authorizedParty, StringComparison.Ordinal))
        {
            context.Fail($"The token's authorized party (azp) must be '{authorizedParty}'.");
            return;
        }

        await base.TokenValidated(context);
    }
}
