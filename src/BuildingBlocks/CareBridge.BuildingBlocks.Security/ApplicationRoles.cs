namespace CareBridge.BuildingBlocks.Security;

/// <summary>
/// The application roles of the machine clients (ADR-018 §3, #73, #99): roles granted to a client application rather than to a
/// person, which it receives in the <c>roles</c> claim of its own client credentials token. Locally each is a client role
/// of the context audience it is for, assigned to the client's service account in the Keycloak realm; in Entra External
/// ID it would be an app role with <c>allowedMemberTypes: Application</c> on that context's API registration
/// (infra/entra/README.md). A persona never holds one, and a machine client holds nothing else
/// (<see cref="SecurityHostingExtensions.AddCareBridgeSecurity{TBuilder}"/> refuses the token otherwise).
/// </summary>
public static class ApplicationRoles
{
    /// <summary>
    /// Records readings from a device feed: the remote-monitoring device simulator (<c>carebridge-device-simulator</c>),
    /// for the monitoring audience only. Grants <see cref="Permissions.Observations.Record"/> and nothing else.
    /// </summary>
    public const string ObservationsIngest = "Observations.Ingest";

    /// <summary>
    /// Populates the synthetic demo (#99): the synthetic data generator and demo reset (<c>carebridge-synthetic-data</c>),
    /// for the care management, monitoring and coordination audiences. Grants what a coordinator and a clinician do to
    /// build the demo caseload through those APIs (<see cref="ApplicationRolePermissions"/>), and nothing of
    /// notifications, insights, audit or administration.
    /// </summary>
    public const string SyntheticDataGenerate = "SyntheticData.Generate";

    /// <summary>Gets every application role.</summary>
    public static IReadOnlyList<string> All { get; } = [ObservationsIngest, SyntheticDataGenerate];

    /// <summary>Returns whether <paramref name="role"/> is one of <see cref="All"/> (ordinal, case-sensitive).</summary>
    /// <param name="role">The role, as in the <c>roles</c> claim.</param>
    /// <returns><see langword="true"/> for an application role.</returns>
    public static bool IsApplicationRole(string? role) => role is not null && All.Contains(role, StringComparer.Ordinal);
}
