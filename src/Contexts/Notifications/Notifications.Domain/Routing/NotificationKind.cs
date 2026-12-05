namespace Notifications.Domain.Routing;

/// <summary>
/// What a notification tells its recipient: one kind per event the context consumes. Each kind has its routing rules and
/// its templates (<see cref="NotificationKinds.TemplateCode"/>).
/// </summary>
public enum NotificationKind
{
    /// <summary>Monitoring raised an alert (<c>carebridge.monitoring.alert-raised</c>).</summary>
    AlertRaised,

    /// <summary>Nobody acknowledged a Critical alert within monitoring's SLA (<c>carebridge.monitoring.alert-escalated</c>).</summary>
    AlertEscalated,

    /// <summary>
    /// An appointment was missed: a no-show, or not completed within its grace period
    /// (<c>carebridge.coordination.appointment-missed</c>).
    /// </summary>
    AppointmentMissed,
}

/// <summary>The stable codes of the notification kinds.</summary>
public static class NotificationKinds
{
    /// <summary>
    /// Gets the template code of a kind: the name of its templates and the <c>templateCode</c> of
    /// <c>notification-sent</c>, for example <c>alert-raised</c>. It never changes once published.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The code.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The kind is not defined.</exception>
    public static string TemplateCode(this NotificationKind kind) => kind switch
    {
        NotificationKind.AlertRaised => "alert-raised",
        NotificationKind.AlertEscalated => "alert-escalated",
        NotificationKind.AppointmentMissed => "appointment-missed",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown notification kind."),
    };

    /// <summary>
    /// Returns whether a kind is about an alert, whose notifications carry its severity and type, and whose routing
    /// rules match by severity.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <returns><see langword="true"/> for <see cref="NotificationKind.AlertRaised"/> and <see cref="NotificationKind.AlertEscalated"/>.</returns>
    public static bool IsAboutAlert(this NotificationKind kind) => kind is NotificationKind.AlertRaised or NotificationKind.AlertEscalated;
}
