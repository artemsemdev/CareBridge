using CareBridge.Bff.Tokens;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;
using Yarp.ReverseProxy.Model;

namespace CareBridge.Bff.Proxy;

/// <summary>
/// Runs in the YARP pipeline before a request is forwarded. It removes any <c>Authorization</c> header the browser
/// sent and, for a context route, attaches <c>Bearer</c> with the session's token for that route's audience
/// (ADR-018 §3). When no token can be had, the request is not forwarded and the browser gets <c>401</c>.
/// </summary>
internal sealed class AccessTokenMiddleware(RequestDelegate next, AudienceTokenProvider tokens)
{
    public async Task InvokeAsync(HttpContext context)
    {
        context.Request.Headers.Remove(HeaderNames.Authorization);

        var route = context.GetReverseProxyFeature().Route.Config;
        if (route.Metadata is null || !route.Metadata.TryGetValue(ProxyRoutes.AudienceMetadata, out var audience))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var token = await tokens.GetTokenAsync(context, audience).ConfigureAwait(false);
        if (token is null)
        {
            await BffProblems.WriteAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "No access token",
                "The session has no valid token for this API. Sign in again.").ConfigureAwait(false);
            return;
        }

        context.Request.Headers.Authorization = $"Bearer {token}";
        await next(context).ConfigureAwait(false);
    }
}
