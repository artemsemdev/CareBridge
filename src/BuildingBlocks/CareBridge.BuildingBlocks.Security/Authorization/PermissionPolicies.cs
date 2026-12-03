using Microsoft.AspNetCore.Authorization;

namespace CareBridge.BuildingBlocks.Security.Authorization;

/// <summary>
/// Builds the authorization policies from <see cref="RolePermissions"/> and <see cref="ApplicationRolePermissions"/>: one
/// policy per permission, named after it, that requires an authenticated caller with one of the roles granting the
/// permission (<see cref="RolesGranting"/>); a fallback policy that requires an authenticated caller on every endpoint
/// without other authorization data (deny by default, ADR-018 §3).
/// </summary>
/// <remarks>
/// Roles are matched in the policies, not turned into permission claims by an <c>IClaimsTransformation</c>. The principal
/// then holds exactly what the identity provider signed, nothing added after validation; the policies are built once at
/// start-up from the matrix and can be inspected (the matrix tests compare them with <see cref="RolePermissions"/>); and a
/// transformation that runs on every authentication would have to construct identities, which the architecture tests
/// forbid outside the test harness (no code path creates a principal).
/// </remarks>
public static class PermissionPolicies
{
    /// <summary>Gets the fallback policy: an authenticated caller, nothing else.</summary>
    public static AuthorizationPolicy Fallback { get; } = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();

    /// <summary>
    /// Gets the roles that grant <paramref name="permission"/>: the persona roles of <see cref="RolePermissions"/>, then
    /// the application roles of <see cref="ApplicationRolePermissions"/>. The authorization-matrix tests expect exactly
    /// these in each policy.
    /// </summary>
    /// <param name="permission">A permission from <see cref="Permissions"/>.</param>
    /// <returns>The roles.</returns>
    /// <exception cref="ArgumentException">The permission is not one of <see cref="Permissions.All"/>.</exception>
    public static IReadOnlyList<string> RolesGranting(string permission) =>
        [.. RolePermissions.RolesWith(permission), .. ApplicationRolePermissions.RolesWith(permission)];

    /// <summary>Builds the policy of one permission.</summary>
    /// <param name="permission">A permission from <see cref="Permissions"/>.</param>
    /// <returns>An authenticated caller whose <c>roles</c> include one that grants the permission.</returns>
    public static AuthorizationPolicy For(string permission)
    {
        var roles = RolesGranting(permission);
        var policy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser();

        // A permission that no role grants (none today) is denied to everyone rather than left open.
        return (roles.Count == 0 ? policy.RequireAssertion(_ => false) : policy.RequireRole(roles)).Build();
    }

    /// <summary>Adds the permission policies and sets the fallback and default policies.</summary>
    /// <param name="options">The authorization options.</param>
    public static void Configure(AuthorizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.FallbackPolicy = Fallback;
        options.DefaultPolicy = Fallback;
        foreach (var permission in Permissions.All)
        {
            options.AddPolicy(permission, For(permission));
        }
    }
}
