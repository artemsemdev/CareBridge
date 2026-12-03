namespace Bff.Tests.Infrastructure;

/// <summary>
/// Recognizes a JSON Web Token by its shape: a base64url header and payload that both start with <c>eyJ</c> (<c>{"</c>),
/// joined by a dot.
/// </summary>
/// <remarks>
/// A bare <c>eyJ</c> check flakes on opaque values: a Data Protection cookie or an encrypted ticket is random
/// base64url or random bytes, and over a few hundred characters <c>eyJ</c> turns up by chance (Shouldly compares strings
/// case-insensitively, which makes it likelier still). Base64url has no dot, so a random value never matches this.
/// </remarks>
internal static class JwtShape
{
    /// <summary>The regular expression of a JWT's header and payload.</summary>
    public const string Pattern = @"eyJ[A-Za-z0-9_-]+\.eyJ[A-Za-z0-9_-]+\.";
}
