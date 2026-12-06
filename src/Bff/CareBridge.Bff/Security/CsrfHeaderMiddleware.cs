using Microsoft.AspNetCore.Http;

namespace CareBridge.Bff.Security;

/// <summary>
/// Requires <c>X-CSRF: 1</c> on every <c>/api/*</c>, <c>/fhir/*</c> and <c>/bff/*</c> request, safe methods included, and answers
/// <c>401</c> without it (ADR-018 §1, RFC 10017 §6.1.3.3.2). A cross-site page cannot add a custom header without a
/// CORS preflight, and the BFF has no CORS policy, so the header proves the request comes from the BFF's own origin.
/// The two browser navigations, <c>GET /bff/login</c> and <c>GET /bff/logout/end-session</c>, and the OIDC callbacks
/// (outside <c>/bff</c>) are exempt.
/// </summary>
/// <remarks>
/// The live hub's WebSocket upgrade (<see cref="BffPaths.LiveHub"/>, #81) cannot carry a header either: a browser's
/// <c>WebSocket</c> sets none. It must instead come from the BFF's own origin (<see cref="BffPaths.IsSameOrigin"/>), or
/// it is <c>403</c>; a browser always sends <c>Origin</c> on a WebSocket handshake and a page cannot forge it. Its
/// <c>negotiate</c> request, which returns the connection token the upgrade needs, still requires the header, and the
/// session cookie is <c>SameSite=Strict</c>. Needs the WebSockets middleware before it, which recognizes an upgrade on
/// HTTP/1.1 and HTTP/2 alike.
/// </remarks>
internal sealed class CsrfHeaderMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (!BffPaths.IsApiOrBff(context.Request) || BffPaths.IsNavigationEndpoint(context.Request))
        {
            return next(context);
        }

        if (context.WebSockets.IsWebSocketRequest && BffPaths.IsLiveHub(context.Request))
        {
            return BffPaths.IsSameOrigin(context.Request)
                ? next(context)
                : BffProblems.WriteAsync(
                    context,
                    StatusCodes.Status403Forbidden,
                    "Cross-origin WebSocket refused",
                    "The live hub accepts WebSocket connections from the BFF's own origin only.");
        }

        var values = context.Request.Headers[BffPaths.CsrfHeader];
        if (values.Count == 1 && string.Equals(values[0], BffPaths.CsrfHeaderValue, StringComparison.Ordinal))
        {
            return next(context);
        }

        return BffProblems.WriteAsync(
            context,
            StatusCodes.Status401Unauthorized,
            "Missing anti-forgery header",
            $"Requests to /api, /fhir and /bff must carry the header {BffPaths.CsrfHeader}: {BffPaths.CsrfHeaderValue}.");
    }
}
