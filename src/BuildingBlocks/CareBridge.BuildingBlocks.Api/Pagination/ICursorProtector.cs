using System.Diagnostics.CodeAnalysis;

namespace CareBridge.BuildingBlocks.Api.Pagination;

/// <summary>
/// Signs (and may encrypt) cursor payloads so a client cannot forge or modify a cursor. The <c>scope</c> binds a
/// cursor to one listing, so a cursor issued for one resource is rejected by another.
/// </summary>
/// <remarks>
/// Two implementations ship: <see cref="HmacCursorProtector"/> when <see cref="PaginationOptions.CursorSigningKey"/>
/// is configured, and <see cref="DataProtectionCursorProtector"/> otherwise.
/// </remarks>
public interface ICursorProtector
{
    /// <summary>Protects <paramref name="payload"/> for <paramref name="scope"/>.</summary>
    /// <param name="scope">The listing the cursor belongs to, for example <c>cases</c>.</param>
    /// <param name="payload">The serialized cursor key.</param>
    /// <returns>The protected bytes.</returns>
    byte[] Protect(string scope, ReadOnlySpan<byte> payload);

    /// <summary>Verifies and unwraps bytes produced by <see cref="Protect"/> for the same <paramref name="scope"/>.</summary>
    /// <param name="scope">The listing the cursor must belong to.</param>
    /// <param name="protectedPayload">The protected bytes.</param>
    /// <param name="payload">The original payload when verification succeeds.</param>
    /// <returns><see langword="true"/> when the bytes are authentic and belong to <paramref name="scope"/>.</returns>
    bool TryUnprotect(string scope, ReadOnlySpan<byte> protectedPayload, [NotNullWhen(true)] out byte[]? payload);
}
