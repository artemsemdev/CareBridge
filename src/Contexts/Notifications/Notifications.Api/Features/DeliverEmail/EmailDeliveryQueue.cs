using Wolverine;

namespace Notifications.Api.Features.DeliverEmail;

/// <summary>One attempt to send the e-mail of a notification, run from the durable local queue <see cref="EmailDeliveryQueue.Name"/>.</summary>
/// <param name="NotificationId">The e-mail notification.</param>
public sealed record SendNotificationEmail(Guid NotificationId);

/// <summary>
/// The durable local queue that sends e-mail after the notification is committed. The consumer stages a
/// <see cref="SendNotificationEmail"/> with the notifications, in the same transaction: the envelope waits in
/// <c>wolverine.wolverine_incoming_envelopes</c>, so it survives a restart, and a failed attempt is scheduled again on the
/// same queue for its retry time. No broker is involved, and the in-app notification never waits for the e-mail.
/// </summary>
internal static class EmailDeliveryQueue
{
    /// <summary>The name of the durable local queue.</summary>
    public const string Name = "email-delivery";

    /// <summary>Routes <see cref="SendNotificationEmail"/> to the durable local queue.</summary>
    /// <param name="wolverine">The Wolverine options.</param>
    public static void Configure(WolverineOptions wolverine)
    {
        ArgumentNullException.ThrowIfNull(wolverine);

        wolverine.PublishMessage<SendNotificationEmail>().ToLocalQueue(Name);
        wolverine.LocalQueue(Name).UseDurableInbox();
    }
}
