using CareBridge.BuildingBlocks.Security;

namespace CareBridge.Bff;

/// <summary>
/// The claims the BFF keeps from the ID token: the standard ones both identity providers emit (ADR-018 §2). The OIDC
/// handler runs with <c>MapInboundClaims = false</c>, so these are the JWT claim names, the same as the services'
/// <see cref="CareBridgeClaimTypes"/>.
/// </summary>
public static class BffClaimTypes
{
    /// <summary>The subject.</summary>
    public const string Subject = CareBridgeClaimTypes.Subject;

    /// <summary>The display name.</summary>
    public const string Name = CareBridgeClaimTypes.Name;

    /// <summary>The user name, for display when <see cref="Name"/> is missing.</summary>
    public const string PreferredUserName = "preferred_username";

    /// <summary>The application roles.</summary>
    public const string Roles = CareBridgeClaimTypes.Roles;

    /// <summary>The identity provider's session ID (OIDC Front-/Back-Channel Logout).</summary>
    public const string SessionId = "sid";

    /// <summary>Gets the claims kept in the session principal; every other ID token claim is dropped.</summary>
    public static IReadOnlySet<string> Kept { get; } =
        new HashSet<string>(StringComparer.Ordinal) { Subject, Name, PreferredUserName, Roles, SessionId };
}
