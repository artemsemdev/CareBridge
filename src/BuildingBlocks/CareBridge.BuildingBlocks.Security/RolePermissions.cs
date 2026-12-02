using System.Collections.Frozen;
using System.Security.Claims;

namespace CareBridge.BuildingBlocks.Security;

/// <summary>
/// The persona role to permission matrix of ADR-018 §4, as data. It is the single source for the authorization policies
/// (<see cref="SecurityHostingExtensions.AddCareBridgeSecurity{TBuilder}"/>), for the permissions a user interface may
/// show (the BFF's <c>/bff/user</c>) and for the expected results of the authorization-matrix tests. A change here is a
/// change to the ADR: <c>tests/BuildingBlocks.Security.Tests</c> parses the ADR's table and compares the two.
/// </summary>
public static class RolePermissions
{
    private static readonly FrozenDictionary<string, FrozenSet<string>> Matrix = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [Roles.CareCoordinator] =
        [
            Permissions.Cases.Read,
            Permissions.Cases.Write,
            Permissions.CarePlans.Read,
            Permissions.CarePlans.Write,
            Permissions.Observations.Read,
            Permissions.Observations.Record,
            Permissions.Alerts.Read,
            Permissions.Alerts.Triage,
            Permissions.Coordination.Read,
            Permissions.Coordination.Write,
            Permissions.Coordination.Assign,
            Permissions.Notifications.Inbox,
            Permissions.Notifications.Send,
            Permissions.Insights.Read,
        ],
        [Roles.Clinician] =
        [
            Permissions.Cases.Read,
            Permissions.CarePlans.Read,
            Permissions.CarePlans.Write,
            Permissions.Observations.Read,
            Permissions.Observations.Record,
            Permissions.Alerts.Read,
            Permissions.Alerts.Triage,
            Permissions.Coordination.Read,
            Permissions.Notifications.Inbox,
            Permissions.Insights.Read,
        ],
        [Roles.OpsManager] =
        [
            Permissions.Cases.Read,
            Permissions.CarePlans.Read,
            Permissions.Alerts.Read,
            Permissions.Coordination.Read,
            Permissions.Coordination.Assign,
            Permissions.Notifications.Inbox,
            Permissions.Notifications.Send,
            Permissions.Insights.Read,
            Permissions.Audit.Read,
            Permissions.Admin.Config,
            Permissions.Admin.DemoReset,
        ],
        [Roles.Auditor] =
        [
            Permissions.Notifications.Inbox,
            Permissions.Audit.Read,
            Permissions.Audit.Verify,
            Permissions.Audit.Export,
        ],
    }.ToFrozenDictionary(entry => entry.Key, entry => entry.Value.ToFrozenSet(StringComparer.Ordinal), StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, IReadOnlyList<string>> RolesByPermission = Permissions.All.ToFrozenDictionary(
        permission => permission,
        permission => (IReadOnlyList<string>)[.. Roles.All.Where(role => Matrix[role].Contains(permission))],
        StringComparer.Ordinal);

    /// <summary>Gets the matrix: each role and the permissions it grants.</summary>
    public static IReadOnlyDictionary<string, FrozenSet<string>> ByRole => Matrix;

    /// <summary>Returns whether <paramref name="role"/> grants <paramref name="permission"/>.</summary>
    /// <param name="role">The role, as in the <c>roles</c> claim.</param>
    /// <param name="permission">The permission.</param>
    /// <returns><see langword="true"/> if the matrix has a tick for the pair; <see langword="false"/> for an unknown role.</returns>
    public static bool Grants(string role, string permission) =>
        Matrix.TryGetValue(role, out var permissions) && permissions.Contains(permission);

    /// <summary>Gets the roles that grant <paramref name="permission"/>, in the order of <see cref="Roles.All"/>.</summary>
    /// <param name="permission">A permission from <see cref="Permissions"/>.</param>
    /// <returns>The roles; empty for a permission that no role grants.</returns>
    /// <exception cref="ArgumentException">The permission is not one of <see cref="Permissions.All"/>.</exception>
    public static IReadOnlyList<string> RolesWith(string permission) =>
        RolesByPermission.TryGetValue(permission, out var roles)
            ? roles
            : throw new ArgumentException($"Unknown permission '{permission}'. Use a constant from {nameof(Permissions)}.", nameof(permission));

    /// <summary>Gets the union of the permissions granted by <paramref name="roles"/>. Unknown roles grant nothing.</summary>
    /// <param name="roles">The roles, as in the <c>roles</c> claim.</param>
    /// <returns>The permissions, in the order of <see cref="Permissions.All"/>.</returns>
    public static IReadOnlyList<string> For(IEnumerable<string> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);

        var granted = roles
            .Where(Matrix.ContainsKey)
            .SelectMany(role => Matrix[role])
            .ToHashSet(StringComparer.Ordinal);
        return [.. Permissions.All.Where(granted.Contains)];
    }

    /// <summary>
    /// Gets the permissions of an authenticated principal: those granted by its <c>roles</c> claims. An anonymous
    /// principal has none. This is what the BFF's <c>/bff/user</c> returns to the user interface.
    /// </summary>
    /// <param name="principal">The validated principal.</param>
    /// <returns>The permissions, in the order of <see cref="Permissions.All"/>.</returns>
    public static IReadOnlyList<string> For(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return principal.Identity?.IsAuthenticated == true
            ? For(principal.FindAll(CareBridgeClaimTypes.Roles).Select(claim => claim.Value))
            : [];
    }
}
