using System.Diagnostics;
using CareBridge.BuildingBlocks.Messaging;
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
using Npgsql;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Runtime.Handlers;

namespace Notifications.Api.Features.Notify;

/// <summary>
/// Turns one consumed event (an alert raised or escalated, an appointment missed) into notifications: routes it with the
/// <see cref="RoutingPolicy"/>, renders each delivery's content from the <see cref="NotificationTemplates"/>, stores one
/// <see cref="Notification"/> per recipient and channel, and stages what follows: <c>notification-sent</c> for each
/// in-app notification (delivered when stored), and a <see cref="SendNotificationEmail"/> on the durable local queue for
/// each e-mail. The event handlers (<see cref="AlertEventsHandler"/>, <see cref="AppointmentEventsHandler"/>) map their
/// event to a <see cref="NotificationTrigger"/> and call <see cref="HandleAsync"/>.
/// </summary>
/// <remarks>
/// Idempotent per recipient and channel: the deliveries that have a notification already (a copy of the event with a new
/// message id, or the second of two copies handled at once, after its retry) are skipped, and the unique index
/// <c>ux_notifications_source_recipient_channel</c> on (kind, source, recipient, channel) refuses a second row. A
/// duplicate therefore never sends a second e-mail.
/// </remarks>
/// <param name="policy">The routing policy, from configuration.</param>
/// <param name="templates">The templates.</param>
/// <param name="links">The link settings: the SPA's address.</param>
/// <param name="metrics">The context's metrics.</param>
/// <param name="logger">The logger.</param>
public sealed partial class Notifier(
    RoutingPolicy policy,
    NotificationTemplates templates,
    IOptions<NotificationLinkOptions> links,
    NotificationsMetrics metrics,
    ILogger<Notifier> logger)
{
    /// <summary>The cooldowns of a lost race for a notification (a unique violation): short, because the winner has committed.</summary>
    public static readonly TimeSpan[] LostRaceRetryDelays =
    [
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(250),
    ];

    /// <summary>
    /// Configures a consumer's handler chain: a lost race (a unique violation) is retried sooner than other failures,
    /// then dead-lettered. Other failures follow the messaging building block's policy.
    /// </summary>
    /// <param name="chain">The handler chain.</param>
    public static void RetryLostRaces(HandlerChain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);

        chain.OnException<DbUpdateException>(exception => exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            .RetryWithCooldown(LostRaceRetryDelays)
            .Then.MoveToErrorQueue();
    }

    /// <summary>
    /// Handles a consumed event: creates its notifications in the handler's transaction, in a span of its own, and
    /// refuses an event no notification can be created from (an empty id, a malformed code, or a rendered text that does
    /// not fit), which breaks the producer's contract or the templates and can never succeed: it is dead-lettered at once
    /// (<see cref="NonTransientMessageException"/>).
    /// </summary>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="trigger">The event.</param>
    /// <param name="now">The creation time.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The messages to cascade.</returns>
    /// <exception cref="NonTransientMessageException">The event cannot be notified.</exception>
    public async Task<OutgoingMessages> HandleAsync(NotificationsDbContext db, NotificationTrigger trigger, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(trigger);

        using var activity = NotificationsTelemetry.ActivitySource.StartActivity("Notify" + trigger.Kind);
        activity?.SetTag(
            trigger is AppointmentMissedTrigger ? NotificationsTelemetry.AppointmentIdAttribute : NotificationsTelemetry.AlertIdAttribute,
            trigger.SourceId);
        activity?.SetTag(NotificationsTelemetry.CaseIdAttribute, trigger.CaseId);

        var outcome = await NotifyAsync(db, trigger, now, cancellationToken);
        if (outcome.Error is { } error)
        {
            var reason = error is DomainError.ValidationFailed refused ? $"{refused.Field}: {refused.Problem}" : error.GetType().Name;
            activity?.SetStatus(ActivityStatusCode.Error, reason);
            throw new NonTransientMessageException($"{trigger.Kind.TemplateCode()} of {trigger.SourceId} cannot be notified ({reason})");
        }

        activity?.SetTag(NotificationsTelemetry.NotificationCountAttribute, outcome.Created.Count);
        LogNotified(outcome.Created.Count, outcome.Skipped, trigger.Kind, trigger.SourceId, trigger.CaseId);
        return outcome.Outgoing;
    }

    /// <summary>Creates the notifications of an event in the caller's transaction, and saves them.</summary>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="trigger">The event.</param>
    /// <param name="now">The creation time.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The outcome: the new notifications and the messages to cascade, or the error that refuses the event.</returns>
    public async Task<NotifyOutcome> NotifyAsync(NotificationsDbContext db, NotificationTrigger trigger, DateTimeOffset now, CancellationToken cancellationToken)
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
                .Where(notification => notification.Kind == trigger.Kind && notification.SourceId == trigger.SourceId)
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Created {Created} notifications ({Skipped} existed already) for {Kind} of {SourceId} of case {CaseId}.")]
    private partial void LogNotified(int created, int skipped, NotificationKind kind, Guid sourceId, Guid caseId);
}

/// <summary>What <see cref="Notifier.NotifyAsync"/> did.</summary>
/// <param name="Created">The new notifications.</param>
/// <param name="Skipped">The deliveries that had their notification already.</param>
/// <param name="Error">The error that refuses the event, or <see langword="null"/>.</param>
/// <param name="Outgoing">The messages to cascade.</param>
public sealed record NotifyOutcome(IReadOnlyList<Notification> Created, int Skipped, DomainError? Error, OutgoingMessages Outgoing);
