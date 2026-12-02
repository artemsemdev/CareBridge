using Microsoft.AspNetCore.Http;

namespace CareBridge.Bff.Security;

/// <summary>
/// Requires <c>X-CSRF: 1</c> on every <c>/api/*</c> and <c>/bff/*</c> request, safe methods included, and answers
/// <c>401</c> without it (ADR-018 §1, RFC 10017 §6.1.3.3.2). A cross-site page cannot add a custom header without a
/// CORS preflight, and the BFF has no CORS policy, so the header proves the request comes from the BFF's own origin.
/// The two browser navigations, <c>GET /bff/login</c> and <c>GET /bff/logout/end-session</c>, and the OIDC callbacks
/// (outside <c>/bff</c>) are exempt.
/// </summary>
internal sealed class CsrfHeaderMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (!BffPaths.IsApiOrBff(context.Request) || BffPaths.IsNavigationEndpoint(context.Request))
        {
            return next(context);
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
            $"Requests to /api and /bff must carry the header {BffPaths.CsrfHeader}: {BffPaths.CsrfHeaderValue}.");
    }
}
