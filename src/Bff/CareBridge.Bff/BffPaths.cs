using Microsoft.AspNetCore.Http;

namespace CareBridge.Bff;

/// <summary>The paths the BFF owns, and how a request is classified by them.</summary>
public static class BffPaths
{
    /// <summary>The prefix of the proxied APIs.</summary>
    public const string Api = "/api";

    /// <summary>
    /// The prefix of the FHIR R4 facade (ADR-022): <c>/fhir/r4/...</c>, proxied to the context that serves each path
    /// (<c>Proxy/FhirRoutes</c>). Treated as an API: the same session, <see cref="CsrfHeader"/> and status codes.
    /// </summary>
    public const string Fhir = "/fhir";

    /// <summary>The prefix of the BFF's own endpoints.</summary>
    public const string Bff = "/bff";

    /// <summary>Starts a login: a browser navigation, <c>GET /bff/login?returnUrl=/local/path</c>.</summary>
    public const string Login = "/bff/login";

    /// <summary>Ends the session: <c>POST /bff/logout</c> with <c>X-CSRF: 1</c>.</summary>
    public const string Logout = "/bff/logout";

    /// <summary>
    /// Completes a logout at the identity provider (RP-initiated logout): a browser navigation to the URL that
    /// <see cref="Logout"/> returned.
    /// </summary>
    public const string EndSession = "/bff/logout/end-session";

    /// <summary>The signed-in user's display claims and permissions.</summary>
    public const string User = "/bff/user";

    /// <summary>The demo personas a visitor may sign in as with one click (#100); exists only with the demo sign-in on.</summary>
    public const string DemoPersonas = "/bff/demo/personas";

    /// <summary>
    /// Signs a demo persona in with one click (#100): <c>POST</c> with <see cref="CsrfHeader"/>; exists only with the demo
    /// sign-in on.
    /// </summary>
    public const string DemoSignIn = "/bff/demo/sign-in";

    /// <summary>
    /// The demo status (#99): synthetic data, the dataset's seed and when the demo was last reset. Anonymous, never about a
    /// patient or a user.
    /// </summary>
    public const string DemoStatus = "/bff/demo/status";

    /// <summary>
    /// The live hub (#81): SignalR, server-to-client pushes. <c>{hub}/negotiate</c> and long polling carry
    /// <see cref="CsrfHeader"/>; the WebSocket upgrade, which a browser cannot give a header, must come from the BFF's
    /// own origin.
    /// </summary>
    public const string LiveHub = "/bff/hubs/live";

    /// <summary>The OIDC redirect URI (the handler's default, registered in the realm).</summary>
    public const string SignInCallback = "/signin-oidc";

    /// <summary>The OIDC post-logout redirect URI (the handler's default, registered in the realm).</summary>
    public const string SignOutCallback = "/signout-callback-oidc";

    /// <summary>The health probes that ServiceDefaults maps.</summary>
    public const string Health = "/health";

    /// <summary>The anti-forgery request header (ADR-018 §1, RFC 10017 §6.1.3.3.2).</summary>
    public const string CsrfHeader = "X-CSRF";

    /// <summary>The only accepted value of <see cref="CsrfHeader"/>.</summary>
    public const string CsrfHeaderValue = "1";

    /// <summary>
    /// Returns whether the request is for an API, FHIR or BFF endpoint, which answers with status codes (401, 403, 429)
    /// and ProblemDetails instead of redirects, and requires <see cref="CsrfHeader"/>.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns><see langword="true"/> for <c>/api/*</c>, <c>/fhir/*</c> and <c>/bff/*</c>.</returns>
    public static bool IsApiOrBff(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.Path.StartsWithSegments(Api, StringComparison.OrdinalIgnoreCase)
            || request.Path.StartsWithSegments(Fhir, StringComparison.OrdinalIgnoreCase)
            || request.Path.StartsWithSegments(Bff, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns whether the request is one of the two browser navigations under <c>/bff</c>, which cannot carry a custom
    /// header and are therefore exempt from <see cref="CsrfHeader"/>: <c>GET /bff/login</c> and
    /// <c>GET /bff/logout/end-session</c>. Neither acts on an existing session: the first starts a login, the second
    /// needs a single-use handle that only the session's own <c>POST /bff/logout</c> returned.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns><see langword="true"/> for the two navigations.</returns>
    public static bool IsNavigationEndpoint(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
            && (request.Path.Equals(Login, StringComparison.OrdinalIgnoreCase)
                || request.Path.Equals(EndSession, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Returns whether the request is for the live hub or one of its sub-paths (<c>/negotiate</c>).</summary>
    /// <param name="request">The request.</param>
    /// <returns><see langword="true"/> under <see cref="LiveHub"/>.</returns>
    public static bool IsLiveHub(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.Path.StartsWithSegments(LiveHub, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns whether the request's <c>Origin</c> is the BFF's own origin, <c>{scheme}://{host}</c> of the request (after
    /// the forwarded headers in Azure). A request without <c>Origin</c> is not same-origin: every browser sends it on a
    /// WebSocket handshake.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns><see langword="true"/> for exactly one <c>Origin</c> equal to the request's origin.</returns>
    public static bool IsSameOrigin(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var origins = request.Headers.Origin;
        return origins.Count == 1
            && string.Equals(origins[0], $"{request.Scheme}://{request.Host.Value}", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns whether <paramref name="url"/> is a local URL that is safe to redirect to after login: it starts with a
    /// single <c>/</c> (not <c>//</c> or <c>/\</c>, which browsers treat as another host) and holds no control
    /// characters. Same rules as ASP.NET Core's <c>IUrlHelper.IsLocalUrl</c>, without the <c>~/</c> form.
    /// </summary>
    /// <param name="url">The candidate URL.</param>
    /// <returns><see langword="true"/> if the URL stays on this origin.</returns>
    public static bool IsLocalUrl(string? url)
    {
        if (string.IsNullOrEmpty(url) || url[0] != '/')
        {
            return false;
        }

        if (url.Length > 1 && (url[1] == '/' || url[1] == '\\'))
        {
            return false;
        }

        return !url.Any(character => char.IsControl(character) || character == '\\');
    }
}
