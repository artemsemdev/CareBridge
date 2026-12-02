using System.Security.Cryptography;
using System.Text;
using CareBridge.Bff.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace CareBridge.Bff.Tokens;

/// <summary>
/// Gets the access token for one context audience (ADR-018 §3, "One token per audience"), cached in memory until
/// shortly before it expires. How it is obtained depends on <see cref="BffOptions.IdentityProvider"/>:
/// <list type="bullet">
/// <item><description>
/// Keycloak: the session's access token exchanged at the identity provider (RFC 8693), with the audience's scope.
/// </description></item>
/// <item><description>
/// Entra External ID (#60): the session's refresh token redeemed for the API's delegated scope
/// (<see cref="BffOptions.ApiScopeTemplate"/>).
/// </description></item>
/// </list>
/// </summary>
/// <remarks>
/// The cache key is the audience plus the SHA-256 of the session's access token. A refreshed session token therefore
/// gets new tokens, and once a session is removed nothing can address its cached tokens any more. The cache is per
/// BFF instance; with more than one replica each asks on its own, which is correct, only less efficient.
/// </remarks>
internal sealed class AudienceTokenProvider(
    OidcTokenClient tokenClient,
    IMemoryCache cache,
    TimeProvider timeProvider,
    IOptions<BffOptions> options)
{
    /// <summary>How long before its expiry a cached token is no longer handed out.</summary>
    public static readonly TimeSpan ExpirySkew = TimeSpan.FromSeconds(30);

    /// <summary>Gets the token for <paramref name="audience"/> for the request's session.</summary>
    /// <param name="httpContext">The request, authenticated by the session cookie.</param>
    /// <param name="audience">The context audience.</param>
    /// <returns>The token, or <see langword="null"/> when the session has no token to start from or the identity provider refused.</returns>
    public async Task<string?> GetTokenAsync(HttpContext httpContext, string audience)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentException.ThrowIfNullOrEmpty(audience);

        var sessionToken = await httpContext.GetTokenAsync("access_token").ConfigureAwait(false);
        if (string.IsNullOrEmpty(sessionToken))
        {
            return null;
        }

        var key = CacheKey(sessionToken, audience);
        var now = timeProvider.GetUtcNow();
        if (cache.TryGetValue<TokenResult>(key, out var cached) && cached is not null && cached.ExpiresAt - ExpirySkew > now)
        {
            return cached.AccessToken;
        }

        var token = await RequestAsync(httpContext, sessionToken, audience).ConfigureAwait(false);
        if (token is null)
        {
            return null;
        }

        var usableUntil = token.ExpiresAt - ExpirySkew;
        if (usableUntil > now)
        {
            cache.Set(key, token, usableUntil);
        }

        return token.AccessToken;
    }

    private async Task<TokenResult?> RequestAsync(HttpContext httpContext, string sessionToken, string audience)
    {
        var bff = options.Value;
        var scope = bff.ScopeFor(audience);

        if (bff.IdentityProvider == BffIdentityProvider.EntraExternalId)
        {
            var refreshToken = await httpContext.GetTokenAsync("refresh_token").ConfigureAwait(false);
            return string.IsNullOrEmpty(refreshToken)
                ? null
                : await tokenClient.RedeemRefreshTokenForScopeAsync(refreshToken, scope, httpContext.RequestAborted).ConfigureAwait(false);
        }

        return await tokenClient.ExchangeAsync(sessionToken, audience, scope, httpContext.RequestAborted).ConfigureAwait(false);
    }

    private static string CacheKey(string sessionToken, string audience) =>
        $"bff:audience-token:{audience}:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sessionToken)))}";
}
