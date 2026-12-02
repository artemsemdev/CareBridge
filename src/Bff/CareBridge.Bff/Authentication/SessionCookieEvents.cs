using System.Globalization;
using CareBridge.Bff.Configuration;
using CareBridge.Bff.Sessions;
using CareBridge.Bff.Tokens;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CareBridge.Bff.Authentication;

/// <summary>
/// The session cookie's events: the absolute lifetime, the access token refresh before expiry, and status codes
/// instead of redirects for API calls.
/// </summary>
internal sealed partial class SessionCookieEvents(
    IOptionsMonitor<BffOptions> options,
    OidcTokenClient tokenClient,
    TimeProvider timeProvider,
    ILogger<SessionCookieEvents> logger) : CookieAuthenticationEvents
{
    /// <summary>Stamps the absolute expiry on a new session (ADR-018 §1: 8 hours).</summary>
    /// <param name="context">The context.</param>
    /// <returns>A task.</returns>
    public override Task SigningIn(CookieSigningInContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (SessionLifetime.GetAbsoluteExpiry(context.Properties) is null)
        {
            SessionLifetime.SetAbsoluteExpiry(
                context.Properties,
                timeProvider.GetUtcNow() + options.CurrentValue.SessionAbsoluteLifetime);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Ends a session past its absolute lifetime, and refreshes the access token when it expires within
    /// <see cref="BffOptions.TokenRefreshThreshold"/>. A refused refresh ends the session.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <returns>A task.</returns>
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var now = timeProvider.GetUtcNow();
        var absoluteExpiry = SessionLifetime.GetAbsoluteExpiry(context.Properties);
        if (absoluteExpiry is null || absoluteExpiry <= now)
        {
            LogSessionEnded(logger, "absolute lifetime reached");
            await EndSessionAsync(context).ConfigureAwait(false);
            return;
        }

        var expiresAt = context.Properties.GetTokenValue("expires_at");
        if (!DateTimeOffset.TryParse(expiresAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var accessTokenExpiry)
            || accessTokenExpiry - options.CurrentValue.TokenRefreshThreshold > now)
        {
            return;
        }

        var refreshToken = context.Properties.GetTokenValue("refresh_token");
        var refreshed = string.IsNullOrEmpty(refreshToken)
            ? null
            : await tokenClient.RefreshAsync(refreshToken, context.HttpContext.RequestAborted).ConfigureAwait(false);
        if (refreshed is null)
        {
            LogSessionEnded(logger, "the access token could not be refreshed");
            await EndSessionAsync(context).ConfigureAwait(false);
            return;
        }

        context.Properties.UpdateTokenValue("access_token", refreshed.AccessToken);
        context.Properties.UpdateTokenValue("expires_at", refreshed.ExpiresAt.ToString("o", CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(refreshed.RefreshToken))
        {
            context.Properties.UpdateTokenValue("refresh_token", refreshed.RefreshToken);
        }

        if (!string.IsNullOrEmpty(refreshed.IdToken))
        {
            context.Properties.UpdateTokenValue("id_token", refreshed.IdToken);
        }

        // Writes the new tokens through the ticket store's RenewAsync; the cookie itself keeps the same session key.
        context.ShouldRenew = true;
    }

    /// <summary>API and BFF calls get 401 with ProblemDetails; browser navigations are sent to <c>/bff/login</c>.</summary>
    /// <param name="context">The context.</param>
    /// <returns>A task.</returns>
    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return BffPaths.IsApiOrBff(context.Request)
            ? BffProblems.WriteAsync(context.HttpContext, StatusCodes.Status401Unauthorized, "Not signed in", "Sign in through /bff/login first.")
            : base.RedirectToLogin(context);
    }

    /// <summary>API and BFF calls get 403 with ProblemDetails; there is no access-denied page.</summary>
    /// <param name="context">The context.</param>
    /// <returns>A task.</returns>
    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return BffProblems.WriteAsync(context.HttpContext, StatusCodes.Status403Forbidden, "Forbidden", "The signed-in user may not do this.");
    }

    private static async Task EndSessionAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();

        // Deletes the server-side session (ITicketStore.RemoveAsync) and the cookie.
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
    }

    [LoggerMessage(EventId = 30, Level = LogLevel.Information, Message = "Ended a BFF session: {Reason}.")]
    private static partial void LogSessionEnded(ILogger logger, string reason);
}
