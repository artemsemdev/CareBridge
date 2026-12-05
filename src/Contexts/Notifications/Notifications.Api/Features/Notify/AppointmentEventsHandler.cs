using CareBridge.BuildingBlocks.Messaging;
using Notifications.Api.Infrastructure.Persistence;
using Notifications.Domain.Routing;
using Wolverine;
using Wolverine.Runtime.Handlers;
using Appointments = Coordination.Contracts;

namespace Notifications.Api.Features.Notify;

/// <summary>
/// Handles coordination's <c>appointment-missed</c> (the notifications subscription on
/// <c>carebridge.coordination.appointment-missed.v1</c>, #269): maps the event to an <see cref="AppointmentMissedTrigger"/>
/// and lets the <see cref="Notifier"/> tell the case's coordinators, in one transaction with the durable inbox and the
/// outbox, like <see cref="AlertEventsHandler"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Who hears about it.</b> The routing rule of <see cref="NotificationKind.AppointmentMissed"/>: by default the care
/// coordinators, in the app only. v2 has no assignment of a coordinator to a case (no context owns users, and no event
/// names one), so "the case's coordinator" is every recipient with the <c>CareCoordinator</c> role, as for a raised alert
/// (see the context's README, "Recipients").
/// </para>
/// <para>
/// <b>At most one notification per recipient and channel.</b> Coordination publishes the event at most once per
/// appointment, but the broker may deliver it more than once and a copy may carry a new message id: the unique index on
/// (kind, appointment, recipient, channel) and the lost-race retry of <see cref="Configure"/> keep one notification.
/// </para>
/// <para>
/// <b>Refused events.</b> An empty appointment or case id, an unknown appointment type or a malformed reason code breaks
/// coordination's contract: the event is dead-lettered at once (<see cref="NonTransientMessageException"/>). A reason
/// code this context does not know yet (the code set may grow) is accepted and shown as the code.
/// </para>
/// <para>
/// A Wolverine message handler. It is public, like every type in its signature, because Wolverine compiles the code that
/// calls it into another assembly.
/// </para>
/// </remarks>
public static class AppointmentEventsHandler
{
    /// <summary>
    /// Wolverine calls this when it builds the handler chain: a lost race (a unique violation) is retried sooner than
    /// other failures (<see cref="Notifier.RetryLostRaces"/>).
    /// </summary>
    /// <param name="chain">The handler chain.</param>
    public static void Configure(HandlerChain chain) => Notifier.RetryLostRaces(chain);

    /// <summary>Handles <c>appointment-missed</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="notifier">Creates the notifications.</param>
    /// <param name="clock">The clock, at the database's precision.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The messages to cascade.</returns>
    public static Task<OutgoingMessages> HandleAsync(
        Appointments.AppointmentMissed message,
        NotificationsDbContext db,
        Notifier notifier,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(clock);

        var trigger = new AppointmentMissedTrigger(
            message.AppointmentId,
            message.CaseId,
            ToDomain(message.AppointmentType),
            message.ScheduledAt,
            message.ReasonCode,
            message.MissedAt);
        return notifier.HandleAsync(db, trigger, clock.GetUtcNow(), cancellationToken);
    }

    /// <summary>Maps coordination's appointment type.</summary>
    /// <param name="type">The contract value.</param>
    /// <returns>The domain value.</returns>
    public static AppointmentType ToDomain(Appointments.AppointmentType type) => type switch
    {
        Appointments.AppointmentType.FollowUp => AppointmentType.FollowUp,
        Appointments.AppointmentType.LabWork => AppointmentType.LabWork,
        Appointments.AppointmentType.Specialist => AppointmentType.Specialist,
        _ => throw new NonTransientMessageException($"The appointment type {type} is unknown."),
    };
}
