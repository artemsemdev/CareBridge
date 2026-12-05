using System.Diagnostics;
using CareBridge.BuildingBlocks.Messaging;
using Notifications.Domain.Common;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;
using Published = Notifications.Contracts;

namespace Notifications.Api.Features.Shared;

/// <summary>
/// Maps the notification's domain events to the published integration events: <see cref="NotificationDelivered"/> to
/// <c>notification-sent</c>. The contract carries ids, the channel, the recipient's user key and the template code; never
/// the address, the subject or the text (ADR-016 §5). The alert id is set only for a notification about an alert.
/// </summary>
internal static class IntegrationEventMapper
{
    /// <summary>Maps a notification's dequeued domain events.</summary>
    /// <param name="notification">The notification.</param>
    /// <param name="domainEvents">Its domain events.</param>
    /// <returns>The integration events, in order.</returns>
    public static IReadOnlyList<Published.NotificationSent> Map(Notification notification, IEnumerable<IDomainEvent> domainEvents)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ArgumentNullException.ThrowIfNull(domainEvents);

        return
        [
            .. domainEvents.Select(domainEvent => domainEvent switch
            {
                NotificationDelivered delivered => new Published.NotificationSent(
                    notification.Id,
                    ToContract(notification.Channel),
                    notification.RecipientKey,
                    notification.Kind.TemplateCode(),
                    delivered.OccurredAt,
                    notification.CaseId,
                    notification.AlertId),
                _ => throw new UnreachableException($"The domain event {domainEvent.GetType().Name} has no integration event mapping."),
            }),
        ];
    }

    /// <summary>Stages each event in the outbox, in order.</summary>
    /// <param name="publisher">The publisher.</param>
    /// <param name="integrationEvents">The events.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when every event is staged.</returns>
    public static async Task PublishAllAsync(
        this IIntegrationEventPublisher publisher,
        IEnumerable<Published.NotificationSent> integrationEvents,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        ArgumentNullException.ThrowIfNull(integrationEvents);

        foreach (var integrationEvent in integrationEvents)
        {
            await publisher.PublishAsync(integrationEvent, cancellationToken);
        }
    }

    /// <summary>Maps the channel to the contract's enum.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>The contract value.</returns>
    public static Published.NotificationChannel ToContract(NotificationChannel channel) => channel switch
    {
        NotificationChannel.InApp => Published.NotificationChannel.InApp,
        NotificationChannel.Email => Published.NotificationChannel.Email,
        _ => throw new UnreachableException($"The channel {channel} has no contract value."),
    };
}
