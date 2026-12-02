namespace CareBridge.Bff.Sessions;

/// <summary>
/// One signed-in browser session. The cookie carries only the opaque session key, protected by Data Protection; the
/// row holds the SHA-256 of that key, so a copy of the table cannot be turned into a valid cookie, and the
/// authentication ticket (claims and tokens), itself encrypted with Data Protection.
/// </summary>
public sealed class UserSession
{
    /// <summary>The length of <see cref="KeyHash"/>: 64 hexadecimal digits.</summary>
    public const int KeyHashLength = 64;

    /// <summary>Gets or sets the SHA-256 of the session key, in lower-case hexadecimal.</summary>
    public required string KeyHash { get; set; }

    /// <summary>Gets or sets the user's subject (<c>sub</c>), to find or end all sessions of a user.</summary>
    public string? Subject { get; set; }

    /// <summary>Gets or sets the identity provider's session ID (<c>sid</c>), for back-channel logout.</summary>
    public string? SessionId { get; set; }

    /// <summary>Gets or sets the protected, serialized authentication ticket.</summary>
    public required byte[] Ticket { get; set; }

    /// <summary>Gets or sets when the session was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets when the ticket was last renewed (sliding expiration or token refresh).</summary>
    public DateTimeOffset RenewedAt { get; set; }

    /// <summary>Gets or sets when the session ends if it is idle (the ticket's expiry).</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Gets or sets when the session ends however active it is.</summary>
    public DateTimeOffset AbsoluteExpiresAt { get; set; }
}
