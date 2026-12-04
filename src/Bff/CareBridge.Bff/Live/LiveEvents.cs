namespace CareBridge.Bff.Live;

/// <summary>
/// The integration events the BFF consumes for live updates (#81): their topics, which are the events' versioned
/// message type names (docs/developer/messaging.md §5), and the BFF's subscription on each. The BFF may not reference a
/// context's Contracts project (tests/Architecture.Tests), so the names are written here and
/// <c>tests/Bff.Tests</c> checks them against the contracts.
/// </summary>
public static class LiveEventTopics
{
    /// <summary>The BFF's subscription on every topic below; the AppHost declares it.</summary>
    public const string Subscription = "bff";

    /// <summary>Monitoring's <c>AlertRaised</c> v1.</summary>
    public const string AlertRaised = "carebridge.monitoring.alert-raised.v1";

    /// <summary>Monitoring's <c>AlertAcknowledged</c> v1.</summary>
    public const string AlertAcknowledged = "carebridge.monitoring.alert-acknowledged.v1";

    /// <summary>Monitoring's <c>AlertResolved</c> v1.</summary>
    public const string AlertResolved = "carebridge.monitoring.alert-resolved.v1";

    /// <summary>Monitoring's <c>AlertEscalated</c> v1.</summary>
    public const string AlertEscalated = "carebridge.monitoring.alert-escalated.v1";

    /// <summary>Notifications' <c>NotificationSent</c> v1.</summary>
    public const string NotificationSent = "carebridge.notifications.notification-sent.v1";

    /// <summary>Coordination's <c>TaskCreated</c> v1.</summary>
    public const string TaskCreated = "carebridge.coordination.task-created.v1";

    /// <summary>Coordination's <c>TaskAssigned</c> v1.</summary>
    public const string TaskAssigned = "carebridge.coordination.task-assigned.v1";

    /// <summary>Coordination's <c>TaskStatusChanged</c> v1.</summary>
    public const string TaskStatusChanged = "carebridge.coordination.task-status-changed.v1";

    /// <summary>Gets every topic, in a fixed order.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        AlertRaised,
        AlertAcknowledged,
        AlertResolved,
        AlertEscalated,
        NotificationSent,
        TaskCreated,
        TaskAssigned,
        TaskStatusChanged,
    ];
}

/// <summary>The client methods of the live hub: what the SPA registers with <c>connection.on(...)</c>.</summary>
public static class LiveMethods
{
    /// <summary>An alert was raised, acknowledged, resolved or escalated: <see cref="AlertChangedPush"/>.</summary>
    public const string AlertChanged = "alertChanged";

    /// <summary>An in-app notification was sent to this user: <see cref="NotificationReceivedPush"/>.</summary>
    public const string NotificationReceived = "notificationReceived";

    /// <summary>A task was created, assigned or changed status: <see cref="TaskChangedPush"/>.</summary>
    public const string TaskChanged = "taskChanged";
}

/// <summary>The push of an alert change. Ids, the change and the severity only; the SPA reads the alert from the API.</summary>
/// <param name="Change"><c>raised</c>, <c>acknowledged</c>, <c>resolved</c> or <c>escalated</c>.</param>
/// <param name="AlertId">The alert.</param>
/// <param name="CaseId">Its case.</param>
/// <param name="Severity"><c>low</c>, <c>medium</c>, <c>high</c> or <c>critical</c>, as the Monitoring API writes it.</param>
/// <param name="ObservationId">On a raised alert, the reading that raised it, if any: the SPA does not toast its own.</param>
public sealed record AlertChangedPush(string Change, Guid AlertId, Guid CaseId, string Severity, Guid? ObservationId = null);

/// <summary>The push of an in-app notification to its recipient. The SPA reads the text from the Notifications API.</summary>
/// <param name="NotificationId">The notification.</param>
/// <param name="AlertId">The alert it is about, if any.</param>
/// <param name="CaseId">The case it is about, if any.</param>
public sealed record NotificationReceivedPush(Guid NotificationId, Guid? AlertId = null, Guid? CaseId = null);

/// <summary>The push of a task change. The SPA reads the task from the Coordination API.</summary>
/// <param name="Change"><c>created</c>, <c>assigned</c> or <c>statusChanged</c>.</param>
/// <param name="TaskId">The task.</param>
/// <param name="CaseId">Its case.</param>
/// <param name="Priority">The priority on <c>created</c> and <c>assigned</c>, as the Coordination API writes it.</param>
/// <param name="Status">The new status on <c>statusChanged</c>, as the Coordination API writes it.</param>
/// <param name="AssignedToYou"><see langword="true"/> on the copy of <c>assigned</c> sent to the assignee only.</param>
public sealed record TaskChangedPush(
    string Change,
    Guid TaskId,
    Guid CaseId,
    string? Priority = null,
    string? Status = null,
    bool? AssignedToYou = null);

/// <summary>One push: a client method and its payload, to the connections of some groups.</summary>
/// <param name="Groups">The groups (<see cref="LiveGroups"/>).</param>
/// <param name="Method">The client method (<see cref="LiveMethods"/>).</param>
/// <param name="Payload">The payload.</param>
public sealed record LivePush(IReadOnlyList<string> Groups, string Method, object Payload);
