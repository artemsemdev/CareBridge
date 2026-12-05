using CareBridge.BuildingBlocks.Messaging;
using Notifications.Api.Infrastructure.Persistence;
using Notifications.Domain.Routing;
using Wolverine;
using Wolverine.Runtime.Handlers;
using Alerts = Monitoring.Contracts;

namespace Notifications.Api.Features.Notify;

/// <summary>
/// Handles monitoring's <c>alert-raised</c> and <c>alert-escalated</c> (the notifications subscription on
/// <c>carebridge.monitoring.alert-raised.v1</c> and <c>carebridge.monitoring.alert-escalated.v1</c>): maps the event to an
/// <see cref="AlertTrigger"/> and lets the <see cref="Notifier"/> create its notifications, in one transaction with the
/// durable inbox and the outbox, so the notifications, their <c>notification-sent</c> events, the queued e-mails and the
/// handled message commit together.
/// </summary>
/// <remarks>
/// <para>
/// <b>At most one notification per recipient and channel.</b> The durable inbox discards a redelivery of the same
/// message id; a copy with a new id finds the notifications and creates nothing; two copies handled at once both decide
/// to create, but the unique index lets only one commit, and <see cref="Configure"/> retries the loser within
/// milliseconds, which then finds the winner's rows.
/// </para>
/// <para>
/// <b>Refused events.</b> An event no notification can be created from (an empty alert or case id, an unknown severity
/// or type, or a rendered text that does not fit) breaks the producer's contract or the templates, and can never
/// succeed: it is dead-lettered at once (<see cref="NonTransientMessageException"/>).
/// </para>
/// <para>
/// A Wolverine message handler. It is public, like every type in its signature, because Wolverine compiles the code that
/// calls it into another assembly.
/// </para>
/// </remarks>
public static class AlertEventsHandler
{
    /// <summary>
    /// Wolverine calls this when it builds each handler chain: a lost race (a unique violation) is retried sooner than
    /// other failures (<see cref="Notifier.RetryLostRaces"/>).
    /// </summary>
    /// <param name="chain">The handler chain.</param>
    public static void Configure(HandlerChain chain) => Notifier.RetryLostRaces(chain);

    /// <summary>Handles <c>alert-raised</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="notifier">Creates the notifications.</param>
    /// <param name="clock">The clock, at the database's precision.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The messages to cascade.</returns>
    public static Task<OutgoingMessages> HandleAsync(
        Alerts.AlertRaised message,
        NotificationsDbContext db,
        Notifier notifier,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(clock);

        var trigger = new AlertTrigger(
            NotificationKind.AlertRaised,
            message.AlertId,
            message.CaseId,
            ToDomain(message.Severity),
            ToDomain(message.AlertType),
            message.RuleCode,
            message.RaisedAt);
        return notifier.HandleAsync(db, trigger, clock.GetUtcNow(), cancellationToken);
    }

    /// <summary>Handles <c>alert-escalated</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="notifier">Creates the notifications.</param>
    /// <param name="clock">The clock, at the database's precision.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The messages to cascade.</returns>
    public static Task<OutgoingMessages> HandleAsync(
        Alerts.AlertEscalated message,
        NotificationsDbContext db,
        Notifier notifier,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(clock);

        var trigger = new AlertTrigger(
            NotificationKind.AlertEscalated,
            message.AlertId,
            message.CaseId,
            ToDomain(message.Severity),
            ToDomain(message.AlertType),
            message.RuleCode,
            message.EscalatedAt);
        return notifier.HandleAsync(db, trigger, clock.GetUtcNow(), cancellationToken);
    }

    /// <summary>Maps monitoring's severity.</summary>
    /// <param name="severity">The contract value.</param>
    /// <returns>The domain value.</returns>
    public static Severity ToDomain(Alerts.AlertSeverity severity) => severity switch
    {
        Alerts.AlertSeverity.Low => Severity.Low,
        Alerts.AlertSeverity.Medium => Severity.Medium,
        Alerts.AlertSeverity.High => Severity.High,
        Alerts.AlertSeverity.Critical => Severity.Critical,
        _ => throw new NonTransientMessageException($"The alert severity {severity} is unknown."),
    };

    /// <summary>Maps monitoring's alert type.</summary>
    /// <param name="type">The contract value.</param>
    /// <returns>The domain value.</returns>
    public static AlertType ToDomain(Alerts.AlertType type) => type switch
    {
        Alerts.AlertType.Threshold => AlertType.Threshold,
        Alerts.AlertType.Trend => AlertType.Trend,
        Alerts.AlertType.MissedMilestone => AlertType.MissedMilestone,
        _ => throw new NonTransientMessageException($"The alert type {type} is unknown."),
    };
}
