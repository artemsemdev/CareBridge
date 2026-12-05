using System.ComponentModel;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;

namespace Notifications.Api.Features.Shared;

/// <summary>
/// One notification of the caller's in-app inbox. It holds no PHI: the ids, the severity and type of an alert, and a text
/// rendered from them and the event; the SPA opens <see cref="Link"/> for the details, which the alert's or the
/// appointment's own API serves.
/// </summary>
internal sealed record NotificationResponse(
    Guid Id,
    [property: Description("What the notification is about: alertRaised, alertEscalated or appointmentMissed.")]
    NotificationKind Kind,
    [property: Description("The alert the notification is about; absent when it is not about an alert.")]
    Guid? AlertId,
    [property: Description("The appointment the notification is about (appointmentMissed); absent otherwise.")]
    Guid? AppointmentId,
    [property: Description("The case of the alert or appointment.")]
    Guid CaseId,
    [property: Description("The alert's severity: low, medium, high or critical; absent when it is not about an alert.")]
    Severity? Severity,
    [property: Description("What raised the alert: threshold, trend or missedMilestone; absent when it is not about an alert.")]
    AlertType? AlertType,
    [property: Description("The title, one line.")]
    string Subject,
    [property: Description("The text, rendered from the notification's template: ids, codes, types and times only, never a reading, name, location or note.")]
    string Body,
    [property: Description("Where the SPA shows the alert or appointment: a site-relative path, for example /alerts?caseId=... or /cases/{caseId}?tab=appointments.")]
    string Link,
    [property: Description("When the notification was created, in UTC. The inbox lists the newest first.")]
    DateTimeOffset CreatedAt,
    [property: Description("When the caller marked it read; absent while it is unread.")]
    DateTimeOffset? ReadAt,
    [property: Description("Whether the caller has read it.")]
    bool IsRead)
{
    /// <summary>Maps an in-app notification.</summary>
    /// <param name="notification">The notification.</param>
    /// <returns>The response.</returns>
    public static NotificationResponse From(Notification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);

        return new NotificationResponse(
            notification.Id,
            notification.Kind,
            notification.AlertId,
            notification.AppointmentId,
            notification.CaseId,
            notification.Severity,
            notification.AlertType,
            notification.Subject,
            notification.Body,
            notification.Link,
            notification.CreatedAt,
            notification.ReadAt,
            notification.IsRead);
    }
}

/// <summary>The caller's unread in-app notifications.</summary>
/// <param name="UnreadCount">How many there are.</param>
internal sealed record UnreadCountResponse(
    [property: Description("How many in-app notifications the caller has not read.")]
    int UnreadCount);

/// <summary>What <c>:markAllRead</c> changed.</summary>
/// <param name="MarkedCount">How many notifications it marked read.</param>
internal sealed record MarkAllReadResponse(
    [property: Description("How many unread notifications were marked read; 0 when there were none.")]
    int MarkedCount);
