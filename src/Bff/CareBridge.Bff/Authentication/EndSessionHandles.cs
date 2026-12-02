using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Memory;

namespace CareBridge.Bff.Authentication;

/// <summary>
/// Single-use handles that carry the ID token hint from <c>POST /bff/logout</c> to the end-session navigation, so the
/// ID token never reaches the browser. A handle is 256 random bits, lives two minutes and works once.
/// </summary>
internal sealed class EndSessionHandles(IMemoryCache cache)
{
    /// <summary>How long a handle can be redeemed.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    /// <summary>Creates a handle for an ID token hint.</summary>
    /// <param name="idToken">The ID token of the ended session, or <see langword="null"/>.</param>
    /// <returns>The handle.</returns>
    public string Create(string? idToken)
    {
        var handle = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        cache.Set(CacheKey(handle), new Entry(idToken), Lifetime);
        return handle;
    }

    /// <summary>Redeems a handle once.</summary>
    /// <param name="handle">The handle from the query string.</param>
    /// <param name="idToken">The ID token hint, which may be <see langword="null"/> for a valid handle.</param>
    /// <returns><see langword="true"/> if the handle was valid and not used before.</returns>
    public bool TryRedeem(string? handle, out string? idToken)
    {
        idToken = null;
        if (string.IsNullOrEmpty(handle) || !cache.TryGetValue<Entry>(CacheKey(handle), out var entry) || entry is null)
        {
            return false;
        }

        cache.Remove(CacheKey(handle));
        idToken = entry.IdToken;
        return true;
    }

    private static string CacheKey(string handle) => $"bff:end-session:{handle}";

    private sealed record Entry(string? IdToken);
}
