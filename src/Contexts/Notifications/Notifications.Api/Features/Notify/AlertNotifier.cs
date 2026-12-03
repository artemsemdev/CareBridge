using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Notifications.Api.Features.DeliverEmail;
using Notifications.Api.Features.Shared;
using Notifications.Api.Infrastructure.Persistence;
using Notifications.Api.Infrastructure.Telemetry;
using Notifications.Api.Infrastructure.Templates;
using Notifications.Domain.Common;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;
using Wolverine;

namespace Notifications.Api.Features.Notify;

/// <summary>
/// Turns one alert event into notifications: routes it with the <see cref="RoutingPolicy"/>, renders each delivery's
/// content from the <see cref="NotificationTemplates"/>, stores one <see cref="Notification"/> per recipient and channel,
/// and stages what follows: <c>notification-sent</c> for each in-app notification (delivered when stored), and a
/// <see cref="SendNotificationEmail"/> on the durable local queue for each e-mail.
/// </summary>
/// <remarks>
/// Idempotent per recipient and channel: the deliveries that have a notification already (a copy of the event with a new
/// message id, or the second of two copies handled at once, after its retry) are skipped, and the unique index
/// <c>ux_notifications_source_recipient_channel</c> on (kind, alert, recipient, channel) refuses a second row. A duplicate
/// therefore never sends a second e-mail.
/// </remarks>
/// <param name="policy">The routing policy, from configuration.</param>
/// <param name="templates">The templates.</param>
/// <param name="links">The link settings: the SPA's address.</param>
/// <param name="metrics">The context's metrics.</param>
public sealed class AlertNotifier(
    RoutingPolicy policy,
    NotificationTemplates templates,
    IOptions<NotificationLinkOptions> links,
    NotificationsMetrics metrics)
{
    /// <summary>Creates the notifications of an alert event in the caller's transaction, and saves them.</summary>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="trigger">The alert event.</param>
    /// <param name="now">The creation time.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The outcome: the new notifications and the messages to cascade, or the error that refuses the event.</returns>
    public async Task<NotifyOutcome> NotifyAsync(NotificationsDbContext db, AlertTrigger trigger, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(trigger);

        var outgoing = new OutgoingMessages();
        var deliveries = policy.Route(trigger);
        if (deliveries.Count == 0)
        {
            return new NotifyOutcome([], Skipped: 0, Error: null, outgoing);
        }

        var existing = (await db.Notifications.AsNoTracking()
                .Where(notification => notification.Kind == trigger.Kind && notification.AlertId == trigger.AlertId)
                .Select(notification => new { notification.RecipientKey, notification.Channel })
                .ToListAsync(cancellationToken))
            .Select(row => (row.RecipientKey, row.Channel))
            .ToHashSet();

        var created = new List<Notification>();
        foreach (var delivery in deliveries.Where(delivery => !existing.Contains((delivery.RecipientKey, delivery.Channel))))
        {
            var rendered = templates.Render(trigger, delivery.Channel, links.Value.SpaBaseUrl!);
            if (rendered is not NotificationContent content)
            {
                return Refused(rendered.Error!);
            }

            var result = Notification.Create(delivery, trigger, content, now);
            if (result is not Notification notification)
            {
                return Refused(result.Error!);
            }

            db.Notifications.Add(notification);
            created.Add(notification);
            if (notification.Channel == NotificationChannel.Email)
            {
                outgoing.Add(new SendNotificationEmail(notification.Id));
            }
            else
            {
                foreach (var sent in IntegrationEventMapper.Map(notification, notification.DequeueDomainEvents()))
                {
                    outgoing.Add(sent);
                }
            }
        }

        if (created.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
            metrics.Created(created);
            metrics.Delivered(NotificationChannel.InApp, created.Count(notification => notification.Channel == NotificationChannel.InApp));
        }

        return new NotifyOutcome(created, deliveries.Count - created.Count, Error: null, outgoing);
    }

    private static NotifyOutcome Refused(DomainError error) => new([], Skipped: 0, error, new OutgoingMessages());
}

/// <summary>What <see cref="AlertNotifier.NotifyAsync"/> did.</summary>
/// <param name="Created">The new notifications.</param>
/// <param name="Skipped">The deliveries that had their notification already.</param>
/// <param name="Error">The error that refuses the event, or <see langword="null"/>.</param>
/// <param name="Outgoing">The messages to cascade.</param>
public sealed record NotifyOutcome(IReadOnlyList<Notification> Created, int Skipped, DomainError? Error, OutgoingMessages Outgoing);
