using System.Collections.Frozen;

namespace CareBridge.BuildingBlocks.Security;

/// <summary>
/// The application role to permission matrix of the machine clients (ADR-018 §3, #73, #99), next to the persona matrix of
/// <see cref="RolePermissions"/>, which stays exactly the ADR-018 §4 table. Least privilege: each application role grants
/// only the permissions its client needs. The permission policies accept a role from either matrix
/// (<see cref="Authorization.PermissionPolicies.RolesGranting"/>).
/// </summary>
public static class ApplicationRolePermissions
{
    private static readonly FrozenDictionary<string, FrozenSet<string>> Matrix = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        // The device simulator records readings through the monitoring API and may read nothing back.
        [ApplicationRoles.ObservationsIngest] = [Permissions.Observations.Record],

        // The synthetic data generator (#99) opens the demo cases and works their plans, records the readings, triages the
        // alerts they raise and works the tasks and appointments, as a coordinator and a clinician would. It reads back
        // only what it must act on (a case, a plan's milestones, the alerts and their tasks), never observations,
        // notifications, insights or the audit log.
        [ApplicationRoles.SyntheticDataGenerate] =
        [
            Permissions.Cases.Read,
            Permissions.Cases.Write,
            Permissions.CarePlans.Read,
            Permissions.CarePlans.Write,
            Permissions.Observations.Record,
            Permissions.Alerts.Read,
            Permissions.Alerts.Triage,
            Permissions.Coordination.Read,
            Permissions.Coordination.Write,
            Permissions.Coordination.Assign,
        ],
    }.ToFrozenDictionary(entry => entry.Key, entry => entry.Value.ToFrozenSet(StringComparer.Ordinal), StringComparer.Ordinal);

    /// <summary>Gets the matrix: each application role and the permissions it grants.</summary>
    public static IReadOnlyDictionary<string, FrozenSet<string>> ByRole => Matrix;

    /// <summary>Returns whether the application role <paramref name="role"/> grants <paramref name="permission"/>.</summary>
    /// <param name="role">The role, as in the <c>roles</c> claim.</param>
    /// <param name="permission">The permission.</param>
    /// <returns><see langword="true"/> if the matrix grants it; <see langword="false"/> for any other role.</returns>
    public static bool Grants(string role, string permission) =>
        Matrix.TryGetValue(role, out var permissions) && permissions.Contains(permission);

    /// <summary>Gets the application roles that grant <paramref name="permission"/>, in the order of <see cref="ApplicationRoles.All"/>.</summary>
    /// <param name="permission">A permission from <see cref="Permissions"/>.</param>
    /// <returns>The roles; empty for most permissions.</returns>
    /// <exception cref="ArgumentException">The permission is not one of <see cref="Permissions.All"/>.</exception>
    public static IReadOnlyList<string> RolesWith(string permission) =>
        Permissions.IsKnown(permission)
            ? [.. ApplicationRoles.All.Where(role => Matrix[role].Contains(permission))]
            : throw new ArgumentException($"Unknown permission '{permission}'. Use a constant from {nameof(Permissions)}.", nameof(permission));
}
