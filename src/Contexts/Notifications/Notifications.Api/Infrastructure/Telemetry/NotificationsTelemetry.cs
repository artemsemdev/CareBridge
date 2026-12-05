using System.Diagnostics;
using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;

namespace Notifications.Api.Infrastructure.Telemetry;

/// <summary>
/// The context's telemetry names. The <see cref="ActivitySource"/> and the meter are both named
/// <c>CareBridge.Notifications</c>, so ServiceDefaults exports them through its <c>CareBridge.*</c> wildcards without any
/// registration (docs/developer/observability.md).
/// </summary>
internal static class NotificationsTelemetry
{
    /// <summary>The name of the context's <see cref="ActivitySource"/> and meter.</summary>
    public const string Name = "CareBridge.Notifications";

    /// <summary>The span attribute that carries the alert's id. Ids are allowed in spans, never in metric tags.</summary>
    public const string AlertIdAttribute = "carebridge.alert.id";

    /// <summary>The span attribute that carries the appointment's id.</summary>
    public const string AppointmentIdAttribute = "carebridge.appointment.id";

    /// <summary>The span attribute that carries the case's id.</summary>
    public const string CaseIdAttribute = "carebridge.case.id";

    /// <summary>The span attribute that carries a notification's id.</summary>
    public const string NotificationIdAttribute = "carebridge.notification.id";

    /// <summary>The span attribute with the number of notifications an event created.</summary>
    public const string NotificationCountAttribute = "carebridge.notifications.count";

    /// <summary>Gets the context's spans: one per use case that is worth its own span in a trace.</summary>
    public static ActivitySource ActivitySource { get; } = new(Name);
}

/// <summary>
/// The context's domain metrics on the <c>CareBridge.Notifications</c> meter. Instruments follow the metric conventions
/// (<c>carebridge.&lt;things&gt;.&lt;what happened&gt;</c>, UCUM units, bounded tag values), which
/// <see cref="CareBridgeMeterExtensions"/> checks when the meter is created. A recipient, an address, an alert, an
/// appointment or a case is never a tag.
/// </summary>
public sealed class NotificationsMetrics
{
    /// <summary>The counter of notifications created, by channel and kind.</summary>
    public const string NotificationsCreated = "carebridge.notifications.created";

    /// <summary>The counter of notifications delivered, by channel: in-app when stored, e-mail when the provider accepted it.</summary>
    public const string NotificationsDelivered = "carebridge.notifications.delivered";

    /// <summary>The counter of failed e-mail attempts, by outcome: retried later, or given up.</summary>
    public const string EmailAttemptsFailed = "carebridge.delivery_attempts.failed";

    private static readonly MetricTagKey ChannelTag = MetricTagKey.Create("carebridge.notification.channel");

    private static readonly MetricTagKey KindTag = MetricTagKey.Create("carebridge.notification.kind");

    private static readonly MetricTagKey OutcomeTag = MetricTagKey.Create("carebridge.delivery_attempt.outcome");

    private readonly Counter<long> _created;

    private readonly Counter<long> _delivered;

    private readonly Counter<long> _emailAttemptsFailed;

    public NotificationsMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.CreateCareBridgeMeter(NotificationsTelemetry.Name);
        _created = meter.CreateCareBridgeCounter(NotificationsCreated, "{notification}", "Notifications created from alert and appointment events, by channel and kind.");
        _delivered = meter.CreateCareBridgeCounter(NotificationsDelivered, "{notification}", "Notifications delivered, by channel: in-app when stored, e-mail when the provider accepted it.");
        _emailAttemptsFailed = meter.CreateCareBridgeCounter(EmailAttemptsFailed, "{attempt}", "Failed e-mail attempts, by outcome: retried later or given up.");
    }

    /// <summary>Records created notifications, after their transaction committed.</summary>
    /// <param name="notifications">The notifications.</param>
    public void Created(IEnumerable<Notification> notifications)
    {
        ArgumentNullException.ThrowIfNull(notifications);

        foreach (var group in notifications.GroupBy(notification => (notification.Channel, notification.Kind)))
        {
            _created.Add(group.Count(), ChannelTag.With(group.Key.Channel), KindTag.With(group.Key.Kind));
        }
    }

    /// <summary>Records delivered notifications.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="count">How many.</param>
    public void Delivered(NotificationChannel channel, int count = 1)
    {
        if (count > 0)
        {
            _delivered.Add(count, ChannelTag.With(channel));
        }
    }

    /// <summary>Records a failed e-mail attempt.</summary>
    /// <param name="outcome">What happens next.</param>
    public void EmailAttemptFailed(EmailAttemptOutcome outcome) => _emailAttemptsFailed.Add(1, OutcomeTag.With(outcome));
}

/// <summary>What happens after a failed e-mail attempt, as a metric tag value.</summary>
public enum EmailAttemptOutcome
{
    /// <summary>Tried again later.</summary>
    Retried,

    /// <summary>No retry left: the e-mail is <see cref="DeliveryStatus.Failed"/>.</summary>
    GaveUp,
}
