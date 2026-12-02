using Microsoft.AspNetCore.Http;

namespace CareBridge.Bff.Security;

/// <summary>
/// Adds the browser security headers to every response, the SPA's and the proxied APIs' alike (#49): a strict
/// Content-Security-Policy, X-Content-Type-Options, Referrer-Policy, X-Frame-Options, Permissions-Policy and the
/// cross-origin isolation headers. HSTS is added by <c>UseHsts</c> outside Development.
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next, string contentSecurityPolicy)
{
    /// <summary>
    /// The policy for the production SPA build. Vite emits only external module scripts and stylesheets under
    /// <c>/assets</c>, so no inline script or style is allowed; small assets may be inlined as <c>data:</c> URLs
    /// (Vite's <c>assetsInlineLimit</c>). The API and the identity provider are reached by navigation or same-origin
    /// fetch only.
    /// </summary>
    public const string StrictPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self' data:; "
        + "connect-src 'self'; manifest-src 'self'; worker-src 'self'; object-src 'none'; base-uri 'none'; "
        + "form-action 'self'; frame-ancestors 'none'; upgrade-insecure-requests";

    /// <summary>
    /// The policy while the BFF proxies the Vite dev server (Aspire run mode only): the React Refresh preamble is an
    /// inline module script and the dev server injects CSS as inline style elements. <c>'self'</c> also covers the HMR
    /// WebSocket on the same origin.
    /// </summary>
    public const string DevServerPolicy =
        "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; "
        + "font-src 'self' data:; connect-src 'self'; manifest-src 'self'; worker-src 'self'; object-src 'none'; "
        + "base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    /// <summary>The browser features the app never uses.</summary>
    public const string PermissionsPolicy =
        "accelerometer=(), autoplay=(), camera=(), display-capture=(), encrypted-media=(), fullscreen=(self), "
        + "geolocation=(), gyroscope=(), magnetometer=(), microphone=(), midi=(), payment=(), "
        + "picture-in-picture=(), publickey-credentials-get=(), screen-wake-lock=(), sync-xhr=(), usb=(), "
        + "xr-spatial-tracking=()";

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy = contentSecurityPolicy;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = PermissionsPolicy;
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            headers["X-Permitted-Cross-Domain-Policies"] = "none";

            // Downstream services and the dev server must not reveal their stack through the BFF.
            headers.Remove("Server");
            headers.Remove("X-Powered-By");
            return Task.CompletedTask;
        });

        return next(context);
    }
}
