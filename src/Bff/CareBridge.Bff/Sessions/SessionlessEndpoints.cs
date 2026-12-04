using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace CareBridge.Bff.Sessions;

/// <summary>
/// The endpoints that serve the SPA itself and need no session: the Vite dev servers' routes in Aspire run mode and the
/// <c>index.html</c> fallback of the build. <see cref="UseSessionlessEndpoints"/> runs them before authentication, as
/// the static files middleware serves the build's files, so a request to one of them reads no session from the
/// database, slides no expiry, spends no rate-limit permit and stays anonymous. In dev server mode a page load is
/// hundreds of module requests, each with the session cookie: read one by one, they took a database connection each
/// and drained the PostgreSQL server that the BFF shares with the contexts. The API and BFF endpoints still read the
/// session on every request, so a logout or an expiry takes effect on the next one (ADR-018 §1).
/// </summary>
internal static class SessionlessEndpoints
{
    /// <summary>The YARP route metadata key that marks a dev server route as sessionless.</summary>
    public const string RouteMetadata = "CareBridge.Sessionless";

    /// <summary>Marks the endpoints as needing no session.</summary>
    /// <typeparam name="TBuilder">The endpoint convention builder.</typeparam>
    /// <param name="builder">The endpoints.</param>
    /// <returns>The same builder.</returns>
    public static TBuilder WithoutSession<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(SessionlessMetadata.Instance);

    /// <summary>
    /// Runs a sessionless endpoint at once and ends the request there; every other request goes on to authentication,
    /// the rate limiter and authorization. Needs routing before it, which selects the endpoint, and the security headers
    /// and the CSRF check, which still apply. A sessionless endpoint is anonymous, so skipping authorization grants
    /// nothing.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <returns>The same application.</returns>
    public static IApplicationBuilder UseSessionlessEndpoints(this IApplicationBuilder app) =>
        app.Use((context, next) =>
            IsSessionless(context) && context.GetEndpoint()?.RequestDelegate is { } endpoint
                ? endpoint(context)
                : next(context));

    /// <summary>
    /// Returns whether the request is for a sessionless endpoint. The catch-alls of the dev server and of the SPA
    /// fallback also match the OpenID Connect handler's own paths (<c>/signin-oidc</c>, <c>/signout-callback-oidc</c>,
    /// <c>/signout-oidc</c>), which the authentication middleware answers before any endpoint runs: those are never
    /// sessionless.
    /// </summary>
    /// <param name="context">The request, after routing.</param>
    /// <returns><see langword="true"/> if the request needs no session.</returns>
    public static bool IsSessionless(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.GetEndpoint()?.Metadata.GetMetadata<SessionlessMetadata>() is null)
        {
            return false;
        }

        var oidc = context.RequestServices.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(OpenIdConnectDefaults.AuthenticationScheme);
        var path = context.Request.Path;
        return path != oidc.CallbackPath && path != oidc.SignedOutCallbackPath && path != oidc.RemoteSignOutPath;
    }

    private sealed class SessionlessMetadata
    {
        public static readonly SessionlessMetadata Instance = new();
    }
}
