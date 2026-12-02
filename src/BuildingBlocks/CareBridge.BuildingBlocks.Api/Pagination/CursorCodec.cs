using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace CareBridge.BuildingBlocks.Api.Pagination;

/// <summary>
/// Encodes the key of the last item on a page into an opaque, tamper-safe cursor and back:
/// <c>base64url(protect(scope, 0x01 || json(key)))</c>. The leading byte is a format version.
/// </summary>
public sealed class CursorCodec(ICursorProtector protector)
{
    /// <summary>The longest cursor accepted, so a client cannot make the server decode arbitrarily large input.</summary>
    public const int MaxCursorLength = 2048;

    private const byte FormatVersion = 1;

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Encodes <paramref name="key"/> as a cursor for <paramref name="scope"/>.</summary>
    /// <typeparam name="TKey">The key type, for example <see cref="Guid"/> or a record of sort column and id.</typeparam>
    /// <param name="key">The key of the last item on the page.</param>
    /// <param name="scope">The listing the cursor belongs to.</param>
    /// <returns>The cursor, safe to put in a URL.</returns>
    public string Encode<TKey>(TKey key, string scope)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);

        var json = JsonSerializer.SerializeToUtf8Bytes(key, SerializerOptions);
        var payload = new byte[json.Length + 1];
        payload[0] = FormatVersion;
        json.CopyTo(payload, 1);

        return Base64Url.EncodeToString(protector.Protect(scope, payload));
    }

    /// <summary>Decodes a cursor produced by <see cref="Encode{TKey}"/> for the same <paramref name="scope"/>.</summary>
    /// <typeparam name="TKey">The key type the cursor was encoded with.</typeparam>
    /// <param name="cursor">The cursor from the request.</param>
    /// <param name="scope">The listing the cursor must belong to.</param>
    /// <param name="key">The decoded key on success.</param>
    /// <returns>
    /// <see langword="false"/> when the cursor is malformed, too long, modified, issued for another scope or holds a
    /// different key type.
    /// </returns>
    public bool TryDecode<TKey>(string? cursor, string scope, [MaybeNullWhen(false)] out TKey key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);

        key = default;
        if (string.IsNullOrEmpty(cursor) || cursor.Length > MaxCursorLength || !Base64Url.IsValid(cursor))
        {
            return false;
        }

        byte[] protectedPayload;
        try
        {
            protectedPayload = Base64Url.DecodeFromChars(cursor);
        }
        catch (FormatException)
        {
            return false;
        }

        if (!protector.TryUnprotect(scope, protectedPayload, out var payload)
            || payload.Length < 2
            || payload[0] != FormatVersion)
        {
            return false;
        }

        try
        {
            var decoded = JsonSerializer.Deserialize<TKey>(payload.AsSpan(1), SerializerOptions);
            if (decoded is null)
            {
                return false;
            }

            key = decoded;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
