namespace CareBridge.BuildingBlocks.Security;

/// <summary>
/// The permissions of ADR-018 §4. A permission is also the name of the authorization policy that requires it, so an
/// endpoint declares it with <c>RequirePermission(Permissions.Cases.Write)</c>. The identity provider issues roles only;
/// permissions exist only in code, and <see cref="RolePermissions"/> maps one to the other.
/// </summary>
public static class Permissions
{
    /// <summary>Gets every permission, in the order of the ADR-018 matrix.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Cases.Read,
        Cases.Write,
        CarePlans.Read,
        CarePlans.Write,
        Observations.Read,
        Observations.Record,
        Alerts.Read,
        Alerts.Triage,
        Coordination.Read,
        Coordination.Write,
        Coordination.Assign,
        Notifications.Inbox,
        Notifications.Send,
        Insights.Read,
        Audit.Read,
        Audit.Verify,
        Audit.Export,
        Admin.Config,
        Admin.DemoReset,
    ];

    /// <summary>Returns whether <paramref name="permission"/> is one of <see cref="All"/> (ordinal, case-sensitive).</summary>
    /// <param name="permission">The permission.</param>
    /// <returns><see langword="true"/> for a known permission.</returns>
    public static bool IsKnown(string? permission) => permission is not null && All.Contains(permission, StringComparer.Ordinal);

    /// <summary>Cases.</summary>
    public static class Cases
    {
        /// <summary>Cases: read.</summary>
        public const string Read = "cases.read";

        /// <summary>Cases: create, update, assign, close.</summary>
        public const string Write = "cases.write";
    }

    /// <summary>Care plans and milestones.</summary>
    public static class CarePlans
    {
        /// <summary>Care plans and milestones: read.</summary>
        public const string Read = "careplans.read";

        /// <summary>Care plans: activate and adjust; milestones: complete and skip.</summary>
        public const string Write = "careplans.write";
    }

    /// <summary>Observations.</summary>
    public static class Observations
    {
        /// <summary>Observations: read.</summary>
        public const string Read = "observations.read";

        /// <summary>Observations: record (manual).</summary>
        public const string Record = "observations.record";
    }

    /// <summary>Alerts.</summary>
    public static class Alerts
    {
        /// <summary>Alerts: read.</summary>
        public const string Read = "alerts.read";

        /// <summary>Alerts: acknowledge, escalate, resolve.</summary>
        public const string Triage = "alerts.triage";
    }

    /// <summary>Tasks and appointments.</summary>
    public static class Coordination
    {
        /// <summary>Tasks and appointments: read.</summary>
        public const string Read = "coordination.read";

        /// <summary>Tasks and appointments: create, complete, schedule.</summary>
        public const string Write = "coordination.write";

        /// <summary>Tasks: reassign between coordinators.</summary>
        public const string Assign = "coordination.assign";
    }

    /// <summary>Notifications.</summary>
    public static class Notifications
    {
        /// <summary>Notifications: the caller's own in-app inbox.</summary>
        public const string Inbox = "notifications.inbox";

        /// <summary>Notifications: send and retry outbound.</summary>
        public const string Send = "notifications.send";
    }

    /// <summary>Dashboard and timelines.</summary>
    public static class Insights
    {
        /// <summary>Dashboard and timelines: read.</summary>
        public const string Read = "insights.read";
    }

    /// <summary>The tamper-evident audit log.</summary>
    public static class Audit
    {
        /// <summary>Audit: read.</summary>
        public const string Read = "audit.read";

        /// <summary>Audit: verify the hash chain.</summary>
        public const string Verify = "audit.verify";

        /// <summary>Audit: export.</summary>
        public const string Export = "audit.export";
    }

    /// <summary>Administration.</summary>
    public static class Admin
    {
        /// <summary>Admin: templates and thresholds.</summary>
        public const string Config = "admin.config";

        /// <summary>Admin: demo data reset.</summary>
        public const string DemoReset = "admin.demo-reset";
    }
}
