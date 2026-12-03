using CareBridge.BuildingBlocks.Security.Actors;
using CareBridge.BuildingBlocks.Security.Authentication;
using CareBridge.BuildingBlocks.Security.Authorization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CareBridge.BuildingBlocks.Security;

/// <summary>Registers and wires the security building block in a context's <c>Program.cs</c> (ADR-018 §3).</summary>
public static class SecurityHostingExtensions
{
    /// <summary>
    /// Makes the service a zero-trust resource server:
    /// <list type="bullet">
    ///   <item>
    ///     <b>Authentication</b>: the real <c>JwtBearer</c> handler, the only scheme. It checks the signature against the
    ///     authority's keys, <c>iss</c>, the context audience, <c>exp</c>/<c>nbf</c>, the RS256 algorithm and that
    ///     <c>azp</c> is the BFF (or a machine client the service trusts, with application roles only). Configuration:
    ///     section <c>CareBridge:Security</c> (<see cref="CareBridgeSecurityOptions"/>).
    ///     The service fails to start if the authority, audience or authorized party is missing.
    ///   </item>
    ///   <item>
    ///     <b>Authorization</b>: one policy per permission, built from <see cref="RolePermissions"/>, and a fallback policy
    ///     that requires an authenticated user on every endpoint (deny by default). Endpoints declare their permission with
    ///     <see cref="PermissionEndpointConventionBuilderExtensions.RequirePermission{TBuilder}"/>; only the health probes
    ///     are anonymous.
    ///   </item>
    ///   <item><b>Actor</b>: <see cref="ICurrentActor"/>, scoped, read from the validated principal.</item>
    /// </list>
    /// Then call <see cref="UseCareBridgeSecurity"/> in the middleware pipeline.
    /// </summary>
    /// <typeparam name="TBuilder">The host builder type.</typeparam>
    /// <param name="builder">The host builder.</param>
    /// <returns>The host builder.</returns>
    public static TBuilder AddCareBridgeSecurity<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;

        services.AddOptions<CareBridgeSecurityOptions>()
            .BindConfiguration(CareBridgeSecurityOptions.SectionName)
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<CareBridgeSecurityOptions>, CareBridgeSecurityOptionsValidator>());

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<JwtBearerOptions>, ConfigureCareBridgeJwtBearer>());

        services.AddAuthorization(PermissionPolicies.Configure);

        services.AddHttpContextAccessor();
        services.TryAddScoped<ICurrentActor, HttpContextCurrentActor>();

        return builder;
    }

    /// <summary>
    /// Adds the authentication and authorization middleware. Call it after <c>UseCareBridgeApi()</c>, so that the exception
    /// handler and the ProblemDetails status-code pages wrap it, and before <c>UseCareBridgeIdempotency()</c> and the
    /// endpoints, so that rejected requests never reach them.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <returns>The application builder.</returns>
    public static IApplicationBuilder UseCareBridgeSecurity(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.UseAuthentication().UseAuthorization();
    }
}
