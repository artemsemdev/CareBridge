using System.Security.Cryptography;
using System.Text;

namespace CareBridge.BuildingBlocks.Security;

/// <summary>
/// Turns a user's subject (<c>sub</c>, <see cref="Actor.Subject"/>) into the <see cref="Guid"/> that integration events
/// carry as <c>&lt;role&gt;UserId</c> (docs/architecture/event-contract-policy.md, section 5). Every context that puts a
/// user in an event uses this function, so the same user has the same id in every event.
/// </summary>
/// <remarks>
/// <para>
/// A subject that is already a GUID (Keycloak's, Entra's object ids) is used as it is. Any other subject, such as the
/// synthetic test personas' <c>synthetic-persona-cora</c>, becomes a name-based UUID: version 8 of RFC 9562 (appendix
/// B.2), the first 16 bytes of SHA-256 over a fixed CareBridge namespace and the subject's UTF-8 bytes. It is stable
/// across processes and releases, and it does not reveal the subject.
/// </para>
/// <para>
/// The mapping is one way: a consumer that needs the person behind a user id asks the identity provider through the BFF,
/// never the event.
/// </para>
/// </remarks>
public static class SubjectUserIds
{
    /// <summary>The namespace of the name-based ids. Never change it: every published user id depends on it.</summary>
    public static readonly Guid Namespace = new("7b1d6a3e-52c4-4f0e-9a43-3c2f6d0b8e15");

    /// <summary>Returns the user id of a subject.</summary>
    /// <param name="subject">The subject of the user's token. Not empty.</param>
    /// <returns>The subject itself when it is a GUID, otherwise its name-based UUID.</returns>
    /// <exception cref="ArgumentException">The subject is empty.</exception>
    public static Guid FromSubject(string subject)
    {
        ArgumentException.ThrowIfNullOrEmpty(subject);

        if (Guid.TryParse(subject, out var id))
        {
            return id;
        }

        var name = Encoding.UTF8.GetBytes(subject);
        var input = new byte[16 + name.Length];
        Namespace.TryWriteBytes(input, bigEndian: true, out _);
        name.CopyTo(input, 16);

        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(input, hash);

        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80); // version 8
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // RFC 9562 variant
        return new Guid(bytes, bigEndian: true);
    }
}
