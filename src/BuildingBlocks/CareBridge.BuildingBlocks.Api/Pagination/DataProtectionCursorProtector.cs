using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace CareBridge.BuildingBlocks.Api.Pagination;

/// <summary>
/// Protects cursors with ASP.NET Core Data Protection (authenticated encryption), with one purpose per scope. Keys
/// are managed and rotated by the Data Protection key ring, so no secret is configured. Replicas of a service must
/// share the key ring (persisted key storage), which the hosting work configures.
/// </summary>
public sealed class DataProtectionCursorProtector(IDataProtectionProvider provider) : ICursorProtector
{
    private const string Purpose = "CareBridge.BuildingBlocks.Api.Pagination.Cursor.v1";

    /// <inheritdoc />
    public byte[] Protect(string scope, ReadOnlySpan<byte> payload)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Protector(scope).Protect(payload.ToArray());
    }

    /// <inheritdoc />
    public bool TryUnprotect(string scope, ReadOnlySpan<byte> protectedPayload, [NotNullWhen(true)] out byte[]? payload)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            payload = Protector(scope).Unprotect(protectedPayload.ToArray());
            return true;
        }
        catch (CryptographicException)
        {
            payload = null;
            return false;
        }
    }

    private IDataProtector Protector(string scope) => provider.CreateProtector(Purpose, scope);
}
