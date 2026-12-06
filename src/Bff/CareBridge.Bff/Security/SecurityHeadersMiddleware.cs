using Microsoft.AspNetCore.Http;

namespace CareBridge.Bff.Security;

/// <summary>
/// Adds the browser security headers to every response, the SPA's and the proxied APIs' alike (#49): a strict
/// Content-Security-Policy, X-Content-Type-Options, Referrer-Policy, X-Frame-Options, Permissions-Policy and the
/// cross-origin isolation headers (COOP, CORP and, since the threat model of #93, COEP). HSTS is added by
/// <c>UseHsts</c> outside Development. Responses of <c>/api</c>, <c>/fhir</c> and <c>/bff</c>, which carry patient data and session
/// state, get <c>Cache-Control: no-store</c> unless the endpoint set its own policy (ASVS 5.0 14.3.2, #93).
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next, string contentSecurityPolicy)
{
    /// <summary>
    /// The policy for the production SPA build. Vite emits only external module scripts under <c>/assets</c>, so no
    /// inline script is allowed. Styles allow <c>'unsafe-inline'</c>: the design system's Radix primitives set inline
    /// <c>style</c> attributes (popover positioning) and Radix and Sonner insert <c>&lt;style&gt;</c> elements at run
    /// time (#52). Inline styles cannot run code, so script injection stays blocked. Small assets may be inlined as
    /// <c>data:</c> URLs (Vite's <c>assetsInlineLimit</c>). The API and the identity provider are reached by
    /// navigation or same-origin fetch only.
    /// </summary>
    public const string StrictPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self' data:; "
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

    /// <summary>The cache policy of API and BFF responses: never stored by the browser or an intermediary.</summary>
    public const string NoStore = "no-store";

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
            // Every resource the app loads is its own (CORP same-origin above), so requiring CORP costs nothing and
            // completes cross-origin isolation (ZAP 90004, Spectre).
            headers["Cross-Origin-Embedder-Policy"] = "require-corp";
            headers["X-Permitted-Cross-Domain-Policies"] = "none";
            if (BffPaths.IsApiOrBff(context.Request) && string.IsNullOrEmpty(headers.CacheControl))
            {
                headers.CacheControl = NoStore;
            }

            // Downstream services and the dev server must not reveal their stack through the BFF.
            headers.Remove("Server");
            headers.Remove("X-Powered-By");
            return Task.CompletedTask;
        });

        return next(context);
    }
}
