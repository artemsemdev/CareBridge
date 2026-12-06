using CareBridge.Bff.Authentication;
using CareBridge.Bff.Demo;
using CareBridge.Bff.Tokens;
using CareBridge.BuildingBlocks.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace CareBridge.Bff.Endpoints;

/// <summary>The BFF's own endpoints under <c>/bff</c> (ADR-018 §1).</summary>
internal static class BffEndpoints
{
    public static IEndpointRouteBuilder MapBffEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // A browser navigation, exempt from X-CSRF: it changes no state of an existing session.
        endpoints.MapGet(BffPaths.Login, Login).AllowAnonymous();

        // Anonymous so that a logout always succeeds, even when the session has already expired.
        endpoints.MapPost(BffPaths.Logout, LogoutAsync).AllowAnonymous();

        // The browser navigation that completes the logout at the identity provider.
        endpoints.MapGet(BffPaths.EndSession, EndSession).AllowAnonymous();

        endpoints.MapGet(BffPaths.User, GetUser).RequireAuthorization();

        // Anonymous: the demo banner (#100) shows before sign-in. Synthetic flag, seed and last reset only (#99).
        endpoints.MapDemoStatus();

        // Anything else under /api, /fhir or /bff that no route claims is a 404, never the SPA's index.html.
        endpoints.Map($"{BffPaths.Api}/{{**rest}}", NotFound);
        endpoints.Map($"{BffPaths.Fhir}/{{**rest}}", NotFound);
        endpoints.Map($"{BffPaths.Bff}/{{**rest}}", NotFound);

        return endpoints;
    }

    /// <summary>
    /// <c>GET /bff/login?returnUrl=/path</c>: starts the authorization code flow and comes back to
    /// <c>returnUrl</c>. Only local URLs are accepted; anything else returns to <c>/</c> (no open redirect).
    /// </summary>
    private static IResult Login(HttpContext httpContext, string? returnUrl)
    {
        var target = BffPaths.IsLocalUrl(returnUrl) ? returnUrl! : "/";
        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            return Results.LocalRedirect(target);
        }

        return Results.Challenge(
            new AuthenticationProperties { RedirectUri = target },
            [OpenIdConnectDefaults.AuthenticationScheme]);
    }

    /// <summary>
    /// <c>POST /bff/logout</c> with <c>X-CSRF: 1</c>: revokes the refresh token, deletes the server-side session and
    /// the cookie, and returns the URL the browser navigates to for the logout at the identity provider.
    /// </summary>
    private static async Task<IResult> LogoutAsync(HttpContext httpContext, OidcTokenClient tokenClient, EndSessionHandles handles)
    {
        var session = await httpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!session.Succeeded)
        {
            return Results.Ok(new LogoutResponse("/"));
        }

        var refreshToken = session.Properties.GetTokenValue("refresh_token");
        if (!string.IsNullOrEmpty(refreshToken))
        {
            await tokenClient.RevokeRefreshTokenAsync(refreshToken, httpContext.RequestAborted);
        }

        var idToken = session.Properties.GetTokenValue("id_token");

        // ITicketStore.RemoveAsync: the old cookie no longer authenticates, wherever a copy of it is.
        await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        var handle = handles.Create(idToken);
        return Results.Ok(new LogoutResponse($"{BffPaths.EndSession}?handle={Uri.EscapeDataString(handle)}"));
    }

    /// <summary>
    /// <c>GET /bff/logout/end-session?handle=...</c>: redirects to the identity provider's end-session endpoint with the
    /// ID token hint (RP-initiated logout), which returns to <c>/signout-callback-oidc</c> and then to <c>/</c>.
    /// </summary>
    private static IResult EndSession(HttpContext httpContext, EndSessionHandles handles, string? handle)
    {
        if (!handles.TryRedeem(handle, out var idToken))
        {
            return Results.LocalRedirect("/");
        }

        if (idToken is not null)
        {
            httpContext.Items[BffAuthenticationExtensions.IdTokenHintItem] = idToken;
        }

        return Results.SignOut(
            new AuthenticationProperties { RedirectUri = "/" },
            [OpenIdConnectDefaults.AuthenticationScheme]);
    }

    /// <summary>
    /// <c>GET /bff/user</c>: the signed-in user's display claims, roles and permissions. Never a token. The
    /// permissions come from the role to permission matrix of the security building block (ADR-018 §4), the same
    /// matrix the services enforce; the user interface uses them only to show or hide actions.
    /// </summary>
    private static IResult GetUser(HttpContext httpContext)
    {
        var user = httpContext.User;
        var roles = user.FindAll(BffClaimTypes.Roles).Select(claim => claim.Value).Distinct(StringComparer.Ordinal).ToList();
        httpContext.Response.Headers.CacheControl = "no-store";

        return Results.Ok(new BffUserResponse(
            user.FindFirst(BffClaimTypes.Subject)?.Value ?? string.Empty,
            user.FindFirst(BffClaimTypes.Name)?.Value ?? user.FindFirst(BffClaimTypes.PreferredUserName)?.Value ?? string.Empty,
            roles,
            RolePermissions.For(user)));
    }

    private static Task NotFound(HttpContext httpContext) =>
        BffProblems.WriteAsync(httpContext, StatusCodes.Status404NotFound, "Not Found", "No API, FHIR or BFF endpoint matches this path.");
}

/// <summary>The body of <c>GET /bff/user</c>.</summary>
/// <param name="Sub">The subject.</param>
/// <param name="Name">The display name.</param>
/// <param name="Roles">The application roles.</param>
/// <param name="Permissions">The permissions the roles grant (ADR-018 §4).</param>
public sealed record BffUserResponse(string Sub, string Name, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions);

/// <summary>The body of <c>POST /bff/logout</c>.</summary>
/// <param name="LogoutUrl">Where the browser navigates next to end the session at the identity provider.</param>
public sealed record LogoutResponse(string LogoutUrl);
