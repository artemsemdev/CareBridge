using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace CareBridge.BuildingBlocks.Api.Pagination;

/// <summary>
/// Signs cursors with HMAC-SHA256: the output is the payload followed by a 32-byte tag computed over the scope and
/// the payload. The payload stays readable (it is only base64url-encoded) but cannot be changed without the key.
/// The key comes from configuration (<see cref="PaginationOptions.CursorSigningKey"/>), never from source code, and
/// must be shared by every replica of a service so a cursor issued by one replica is accepted by another.
/// </summary>
public sealed class HmacCursorProtector : ICursorProtector
{
    private const int TagLength = HMACSHA256.HashSizeInBytes;

    private readonly byte[] _key;

    /// <summary>Initializes a new instance of the <see cref="HmacCursorProtector"/> class.</summary>
    /// <param name="key">The secret key, at least <see cref="PaginationOptions.MinimumSigningKeyBytes"/> bytes.</param>
    public HmacCursorProtector(ReadOnlySpan<byte> key)
    {
        if (key.Length < PaginationOptions.MinimumSigningKeyBytes)
        {
            throw new ArgumentException(
                $"The cursor signing key must be at least {PaginationOptions.MinimumSigningKeyBytes} bytes.", nameof(key));
        }

        _key = key.ToArray();
    }

    /// <inheritdoc />
    public byte[] Protect(string scope, ReadOnlySpan<byte> payload)
    {
        ArgumentNullException.ThrowIfNull(scope);

        var output = new byte[payload.Length + TagLength];
        payload.CopyTo(output);
        ComputeTag(scope, payload, output.AsSpan(payload.Length));
        return output;
    }

    /// <inheritdoc />
    public bool TryUnprotect(string scope, ReadOnlySpan<byte> protectedPayload, [NotNullWhen(true)] out byte[]? payload)
    {
        ArgumentNullException.ThrowIfNull(scope);

        payload = null;
        if (protectedPayload.Length < TagLength)
        {
            return false;
        }

        var body = protectedPayload[..^TagLength];
        Span<byte> expected = stackalloc byte[TagLength];
        ComputeTag(scope, body, expected);

        if (!CryptographicOperations.FixedTimeEquals(expected, protectedPayload[^TagLength..]))
        {
            return false;
        }

        payload = body.ToArray();
        return true;
    }

    private void ComputeTag(string scope, ReadOnlySpan<byte> payload, Span<byte> destination)
    {
        // MAC input: UTF-8 scope, a 0x00 separator, then the payload. The separator keeps ("ab", "c") and ("a", "bc")
        // apart, and a scope never contains 0x00 in practice.
        var scopeBytes = Encoding.UTF8.GetBytes(scope);
        var input = new byte[scopeBytes.Length + 1 + payload.Length];
        scopeBytes.CopyTo(input, 0);
        payload.CopyTo(input.AsSpan(scopeBytes.Length + 1));

        HMACSHA256.HashData(_key, input, destination);
    }
}
