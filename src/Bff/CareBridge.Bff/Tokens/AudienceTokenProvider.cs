using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;

namespace CareBridge.Bff.Tokens;

/// <summary>
/// Gets the access token for one context audience (ADR-018 §3, "One token per audience"): the session's access token
/// exchanged at the identity provider, cached in memory until shortly before it expires.
/// </summary>
/// <remarks>
/// The cache key is the audience plus the SHA-256 of the session's access token. A refreshed session token therefore
/// gets new exchanged tokens, and once a session is removed nothing can address its cached tokens any more. The cache
/// is per BFF instance; with more than one replica each exchanges on its own, which is correct, only less efficient.
/// </remarks>
internal sealed class AudienceTokenProvider(OidcTokenClient tokenClient, IMemoryCache cache, TimeProvider timeProvider)
{
    /// <summary>How long before its expiry a cached token is no longer handed out.</summary>
    public static readonly TimeSpan ExpirySkew = TimeSpan.FromSeconds(30);

    /// <summary>Gets the token for <paramref name="audience"/> for the request's session.</summary>
    /// <param name="httpContext">The request, authenticated by the session cookie.</param>
    /// <param name="audience">The context audience.</param>
    /// <returns>The token, or <see langword="null"/> when the session has no access token or the exchange was refused.</returns>
    public async Task<string?> GetTokenAsync(HttpContext httpContext, string audience)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentException.ThrowIfNullOrEmpty(audience);

        var subjectToken = await httpContext.GetTokenAsync("access_token").ConfigureAwait(false);
        if (string.IsNullOrEmpty(subjectToken))
        {
            return null;
        }

        var key = CacheKey(subjectToken, audience);
        var now = timeProvider.GetUtcNow();
        if (cache.TryGetValue<TokenResult>(key, out var cached) && cached is not null && cached.ExpiresAt - ExpirySkew > now)
        {
            return cached.AccessToken;
        }

        var exchanged = await tokenClient.ExchangeAsync(subjectToken, audience, httpContext.RequestAborted).ConfigureAwait(false);
        if (exchanged is null)
        {
            return null;
        }

        var usableUntil = exchanged.ExpiresAt - ExpirySkew;
        if (usableUntil > now)
        {
            cache.Set(key, exchanged, usableUntil);
        }

        return exchanged.AccessToken;
    }

    private static string CacheKey(string subjectToken, string audience) =>
        $"bff:audience-token:{audience}:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(subjectToken)))}";
}
