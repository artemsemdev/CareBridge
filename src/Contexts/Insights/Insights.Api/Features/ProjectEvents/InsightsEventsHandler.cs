using Insights.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Runtime.Handlers;
using Cm = CareManagement.Contracts;
using Co = Coordination.Contracts;
using Mo = Monitoring.Contracts;
using No = Notifications.Contracts;

namespace Insights.Api.Features.ProjectEvents;

/// <summary>
/// Handles every integration event insights consumes (the <c>insights</c> subscription on each topic): hands it to the
/// <see cref="EventProjector"/>, which archives it by its id and projects it, in one transaction with the durable inbox.
/// </summary>
/// <remarks>
/// <para>
/// <b>Concurrent events.</b> Two events that change the same projection row at once (a case's <c>case-opened</c> and its
/// move to Active at intake, a task's creation and its assignment) do not race for it: the second waits for the first's
/// lock on the row and merges into the committed row (<c>ProjectionRowLocks</c>, #318). The daily alert counts, which
/// every alert event of a day and severity shares, are added atomically, and a concurrent writer waits for the row
/// (<c>ProjectionWriter</c>, #280). The merges are order-independent, so the result is the one either order gives. Should
/// a projection still fail with a concurrency conflict or a unique violation, <see cref="Configure"/> retries it within
/// milliseconds.
/// </para>
/// <para>
/// <b>Refused events.</b> An event that breaks its contract can never be projected and is dead-lettered at once
/// (<c>NonTransientMessageException</c>, from the contract mapper).
/// </para>
/// <para>
/// A Wolverine message handler. It is public, like every type in its signatures, because Wolverine compiles the code that
/// calls it into another assembly.
/// </para>
/// </remarks>
public static class InsightsEventsHandler
{
    /// <summary>The cooldowns of a lost race for a projection row: short, because the winner has committed.</summary>
    public static readonly TimeSpan[] LostRaceRetryDelays =
    [
        TimeSpan.FromMilliseconds(20),
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(250),
        TimeSpan.FromMilliseconds(500),
    ];

    /// <summary>
    /// Wolverine calls this when it builds each handler chain: a lost race (a concurrency conflict or a unique violation)
    /// is retried sooner than other failures, then dead-lettered. Other failures follow the messaging building block's
    /// policy.
    /// </summary>
    /// <param name="chain">The handler chain.</param>
    public static void Configure(HandlerChain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);

        chain.OnException<DbUpdateConcurrencyException>()
            .Or<DbUpdateException>(exception => exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            .RetryWithCooldown(LostRaceRetryDelays)
            .Then.MoveToErrorQueue();
    }

    /// <summary>Handles <c>case-opened</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Cm.CaseOpened message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>case-status-changed</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Cm.CaseStatusChanged message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>care-plan-activated</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Cm.CarePlanActivated message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>milestone-completed</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Cm.MilestoneCompleted message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>milestone-skipped</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Cm.MilestoneSkipped message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>milestone-missed</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Cm.MilestoneMissed message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>observation-recorded</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Mo.ObservationRecorded message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>alert-raised</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Mo.AlertRaised message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>alert-acknowledged</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Mo.AlertAcknowledged message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>alert-resolved</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Mo.AlertResolved message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>alert-escalated</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Mo.AlertEscalated message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>task-created</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Co.TaskCreated message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>task-assigned</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Co.TaskAssigned message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>task-status-changed</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Co.TaskStatusChanged message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>task-completed</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Co.TaskCompleted message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>appointment-booked</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Co.AppointmentBooked message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>appointment-status-changed</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Co.AppointmentStatusChanged message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>appointment-completed</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Co.AppointmentCompleted message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>appointment-missed</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(Co.AppointmentMissed message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    /// <summary>Handles <c>notification-sent</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="envelope">Its envelope: the id is the event id.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="projector">Archives and projects the event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is projected.</returns>
    public static Task HandleAsync(No.NotificationSent message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken) =>
        ProjectAsync(message, envelope, db, projector, cancellationToken);

    private static async Task ProjectAsync(object message, Envelope envelope, InsightsDbContext db, EventProjector projector, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(projector);

        await projector.ProjectAsync(db, envelope.Id, message, cancellationToken);
    }
}
