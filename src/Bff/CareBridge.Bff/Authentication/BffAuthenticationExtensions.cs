using System.Security.Claims;
using CareBridge.Bff.Configuration;
using CareBridge.Bff.Demo;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace CareBridge.Bff.Authentication;

/// <summary>
/// The BFF's authentication (ADR-018 §1): the ASP.NET Core OpenID Connect handler as a confidential client with the
/// authorization code flow and PKCE (S256), and a <c>__Host-</c> session cookie whose ticket lives in the server-side
/// store.
/// </summary>
internal static partial class BffAuthenticationExtensions
{
    /// <summary>The session cookie name. The <c>__Host-</c> prefix makes the browser require Secure, Path=/ and no Domain.</summary>
    public const string SessionCookieName = "__Host-carebridge-session";

    /// <summary>The name prefix of the OIDC handler's correlation cookie during a sign-in.</summary>
    public const string CorrelationCookiePrefix = "__Secure-carebridge.correlation.";

    /// <summary>The name prefix of the OIDC handler's nonce cookie during a sign-in.</summary>
    public const string NonceCookiePrefix = "__Secure-carebridge.nonce.";

    /// <summary>The <see cref="HttpContext.Items"/> key that carries the ID token hint to the sign-out redirect.</summary>
    public const string IdTokenHintItem = "CareBridge.Bff.IdTokenHint";

    public static IServiceCollection AddBffAuthentication(this IServiceCollection services)
    {
        services.AddSingleton<SessionCookieEvents>();

        services
            .AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                // Challenges go through the cookie handler, which answers API calls with 401 and sends navigations to
                // /bff/login; only /bff/login challenges the OIDC handler.
                options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultSignOutScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie()
            .AddOpenIdConnect();

        services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<IOptions<BffOptions>, ITicketStore>((cookie, bff, store) =>
            {
                cookie.Cookie.Name = SessionCookieName;
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                cookie.Cookie.SameSite = SameSiteMode.Strict;
                cookie.Cookie.Path = "/";
                cookie.Cookie.Domain = null;
                cookie.Cookie.IsEssential = true;

                // The ticket's expiry is the idle timeout, slid forward on use; the absolute lifetime is checked by
                // SessionCookieEvents. The cookie itself is a browser-session cookie (no Expires attribute).
                cookie.ExpireTimeSpan = bff.Value.SessionIdleTimeout;
                cookie.SlidingExpiration = true;
                cookie.SessionStore = store;

                cookie.LoginPath = BffPaths.Login;
                cookie.ReturnUrlParameter = "returnUrl";
                cookie.EventsType = typeof(SessionCookieEvents);
            });

        services.AddOptions<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme)
            .Configure<IOptions<BffOptions>>((oidc, bff) => ConfigureOpenIdConnect(oidc, bff.Value));

        return services;
    }

    private static void ConfigureOpenIdConnect(OpenIdConnectOptions oidc, BffOptions bff)
    {
        oidc.Authority = bff.Authority;
        oidc.RequireHttpsMetadata = bff.RequireHttpsMetadata;
        oidc.ClientId = bff.ClientId;
        oidc.ClientSecret = bff.ClientSecret;
        oidc.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;

        // Authorization code flow with PKCE (S256); no implicit flow, no ROPC.
        oidc.ResponseType = OpenIdConnectResponseType.Code;
        oidc.UsePkce = true;

        // The callback is a top-level GET, not the handler's default form_post: a cross-site POST would not carry the
        // correlation and nonce cookies, and a SameSite=Strict cookie set in its response would be dropped.
        oidc.ResponseMode = OpenIdConnectResponseMode.Query;

        oidc.Scope.Clear();
        oidc.Scope.Add(OpenIdConnectScope.OpenId);
        oidc.Scope.Add("profile");

        // Keycloak issues a refresh token with openid; Entra only with offline_access, and the BFF needs one to refresh the
        // session and to get a token per API scope (#60). Keycloak would turn offline_access into an offline token, so it
        // is asked for only from Entra.
        if (bff.IdentityProvider == BffIdentityProvider.EntraExternalId)
        {
            oidc.Scope.Add(OpenIdConnectScope.OfflineAccess);
        }

        // Access, refresh and ID tokens go into the ticket, which the server-side store keeps; never into the cookie.
        oidc.SaveTokens = true;
        oidc.GetClaimsFromUserInfoEndpoint = false;
        oidc.MapInboundClaims = false;
        oidc.TokenValidationParameters.NameClaimType = BffClaimTypes.Name;
        oidc.TokenValidationParameters.RoleClaimType = BffClaimTypes.Roles;
        oidc.DisableTelemetry = true;

        oidc.CallbackPath = BffPaths.SignInCallback;
        oidc.SignedOutCallbackPath = BffPaths.SignOutCallback;
        oidc.SignedOutRedirectUri = "/";

        // The sign-in's short-lived correlation and nonce cookies carry the __Secure- prefix (ASVS 5.0 3.3.1, #93): their
        // path is the callback, so __Host- is not possible.
        oidc.CorrelationCookie.Name = CorrelationCookiePrefix;
        oidc.NonceCookie.Name = NonceCookiePrefix;
        oidc.CorrelationCookie.SameSite = SameSiteMode.Lax;
        oidc.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
        oidc.NonceCookie.SameSite = SameSiteMode.Lax;
        oidc.NonceCookie.SecurePolicy = CookieSecurePolicy.Always;

        oidc.Events.OnRedirectToIdentityProvider = AddLoginHint;
        oidc.Events.OnTokenValidated = KeepOnlyStandardClaims;
        oidc.Events.OnRedirectToIdentityProviderForSignOut = AddIdTokenHint;
        oidc.Events.OnRemoteFailure = HandleRemoteFailure;
    }

    /// <summary>
    /// The demo sign-in (#100) names the persona in <c>login_hint</c>, the standard OIDC hint, so the identity provider's
    /// log and login form show whom the BFF signs in. The item leaves the properties here, before the handler protects
    /// them into the state. A sign-in through <c>/bff/login</c> never has it.
    /// </summary>
    private static Task AddLoginHint(RedirectContext context)
    {
        if (context.Properties.Items.Remove(DemoSignInEndpoints.LoginHintItem, out var hint) && !string.IsNullOrEmpty(hint))
        {
            context.ProtocolMessage.LoginHint = hint;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Keeps the claims the BFF needs (<see cref="BffClaimTypes.Kept"/>) and drops the protocol claims of the ID token
    /// (<c>nonce</c>, <c>at_hash</c>, <c>aud</c>, ...).
    /// </summary>
    private static Task KeepOnlyStandardClaims(TokenValidatedContext context)
    {
        if (context.Principal?.Identity is ClaimsIdentity identity)
        {
            var kept = new ClaimsIdentity(
                identity.Claims.Where(claim => BffClaimTypes.Kept.Contains(claim.Type)),
                identity.AuthenticationType,
                BffClaimTypes.Name,
                BffClaimTypes.Roles);
            context.Principal = new ClaimsPrincipal(kept);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// RP-initiated logout: the session is already gone when the browser comes back for the end-session redirect, so
    /// <c>POST /bff/logout</c> hands the ID token hint over through the server-side handle store.
    /// </summary>
    private static Task AddIdTokenHint(RedirectContext context)
    {
        if (context.HttpContext.Items.TryGetValue(IdTokenHintItem, out var hint) && hint is string idToken)
        {
            context.ProtocolMessage.IdTokenHint = idToken;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// A failed or cancelled sign-in (an error from the identity provider, an expired correlation cookie) sends the
    /// browser back to the SPA instead of an error page.
    /// </summary>
    private static Task HandleRemoteFailure(RemoteFailureContext context)
    {
        var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(BffAuthenticationExtensions));
        LogSignInFailed(logger, context.Failure);
        context.Response.Redirect("/?signin=failed");
        context.HandleResponse();
        return Task.CompletedTask;
    }

    [LoggerMessage(EventId = 40, Level = LogLevel.Warning, Message = "An OIDC sign-in failed.")]
    private static partial void LogSignInFailed(ILogger logger, Exception? exception);
}
