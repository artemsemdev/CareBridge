namespace CareBridge.BuildingBlocks.Security;

/// <summary>
/// The application roles of ADR-018 §4, exactly as the identity provider (Keycloak locally, Entra External ID in
/// Azure) emits them in the <c>roles</c> claim. Code does not check roles: endpoints require a permission, and
/// <see cref="RolePermissions"/> decides which roles grant it.
/// </summary>
public static class Roles
{
    /// <summary>Runs the caseload day to day: outreach, tasks, appointments, alert triage (persona Cora).</summary>
    public const string CareCoordinator = "CareCoordinator";

    /// <summary>Clinical review of escalated cases, observations and care plans (persona Dr. Lee).</summary>
    public const string Clinician = "Clinician";

    /// <summary>Team workload, SLA dashboards, configuration, demo reset (persona Omar).</summary>
    public const string OpsManager = "OpsManager";

    /// <summary>Independent review of the tamper-evident audit log (persona Ava).</summary>
    public const string Auditor = "Auditor";

    /// <summary>Gets every role, in the order of the ADR-018 matrix columns.</summary>
    public static IReadOnlyList<string> All { get; } = [CareCoordinator, Clinician, OpsManager, Auditor];
}
