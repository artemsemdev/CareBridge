using CareBridge.BuildingBlocks.Security.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace CareBridge.BuildingBlocks.Testing.Auth;

/// <summary>Points a service that uses <c>AddCareBridgeSecurity</c> at a <see cref="TestTokenIssuer"/>.</summary>
public static class TestSecurityWebHostBuilderExtensions
{
    /// <summary>
    /// Configures the service under test to trust <paramref name="issuer"/>, without replacing any part of
    /// authentication or authorization:
    /// <list type="bullet">
    ///   <item>
    ///     the <c>CareBridge:Security</c> settings: <see cref="TestTokenIssuer.DefaultIssuer"/> as the authority,
    ///     <paramref name="audience"/> and the BFF as the authorized party, exactly as the AppHost passes them;
    ///   </item>
    ///   <item>
    ///     the issuer and signing key the real <c>JwtBearer</c> handler would read from the authority's discovery document,
    ///     given to it directly, so nothing is downloaded. Every validation rule of the service still applies;
    ///   </item>
    ///   <item>
    ///     the <see cref="AuthorizationProbe"/>, which only acts on requests that carry its header and lets the matrix tests
    ///     stop an authorized request before the endpoint runs.
    ///   </item>
    /// </list>
    /// Call it from <c>WebApplicationFactory.ConfigureWebHost</c>.
    /// </summary>
    /// <param name="builder">The web host builder.</param>
    /// <param name="issuer">The test token issuer.</param>
    /// <param name="audience">The context audience the service accepts, for example <c>carebridge-care-management</c>.</param>
    /// <returns>The same builder.</returns>
    public static IWebHostBuilder UseCareBridgeTestTokens(this IWebHostBuilder builder, TestTokenIssuer issuer, string audience)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);

        const string section = CareBridgeSecurityOptions.SectionName;
        builder.UseSetting($"{section}:{nameof(CareBridgeSecurityOptions.Authority)}", TestTokenIssuer.DefaultIssuer);
        builder.UseSetting($"{section}:{nameof(CareBridgeSecurityOptions.Audience)}", audience);
        builder.UseSetting($"{section}:{nameof(CareBridgeSecurityOptions.AuthorizedParty)}", TestTokenIssuer.DefaultAuthorizedParty);

        builder.ConfigureServices(services =>
        {
            // JwtBearer's post-configuration turns a preset Configuration into a static configuration manager instead of
            // one that downloads the discovery document from the authority.
            services.Configure<JwtBearerOptions>(
                JwtBearerDefaults.AuthenticationScheme,
                options => options.Configuration = issuer.CreateOpenIdConfiguration());
            services.AddSingleton<IAuthorizationMiddlewareResultHandler, AuthorizationProbe>();
        });

        return builder;
    }
}
