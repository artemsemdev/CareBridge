using System.Diagnostics;
using CareBridge.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Notifications.Api.Infrastructure.Persistence;
using Notifications.Api.Infrastructure.Telemetry;
using Notifications.Domain.Common;
using Notifications.Domain.Routing;
using Npgsql;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Runtime.Handlers;
using Alerts = Monitoring.Contracts;

namespace Notifications.Api.Features.Notify;

/// <summary>
/// Handles monitoring's <c>alert-raised</c> and <c>alert-escalated</c> (the notifications subscription on
/// <c>carebridge.monitoring.alert-raised.v1</c> and <c>carebridge.monitoring.alert-escalated.v1</c>): maps the event to an
/// <see cref="AlertTrigger"/> and lets the <see cref="AlertNotifier"/> create its notifications, in one transaction with
/// the durable inbox and the outbox, so the notifications, their <c>notification-sent</c> events, the queued e-mails and
/// the handled message commit together.
/// </summary>
/// <remarks>
/// <para>
/// <b>At most one notification per recipient and channel.</b> The durable inbox discards a redelivery of the same
/// message id; a copy with a new id finds the notifications and creates nothing; two copies handled at once both decide
/// to create, but the unique index lets only one commit, and <see cref="Configure"/> retries the loser within
/// milliseconds, which then finds the winner's rows.
/// </para>
/// <para>
/// <b>Refused events.</b> An event no notification can be created from (an empty alert or case id, or a rendered text that
/// does not fit) breaks the producer's contract or the templates, and can never succeed: it is dead-lettered at once
/// (<see cref="NonTransientMessageException"/>).
/// </para>
/// <para>
/// A Wolverine message handler. It is public, like every type in its signature, because Wolverine compiles the code that
/// calls it into another assembly.
/// </para>
/// </remarks>
public sealed partial class AlertEventsHandler
{
    /// <summary>The cooldowns of a lost race for a notification (a unique violation): short, because the winner has committed.</summary>
    public static readonly TimeSpan[] LostRaceRetryDelays =
    [
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(250),
    ];

    /// <summary>
    /// Wolverine calls this when it builds each handler chain: a lost race (a unique violation) is retried sooner than
    /// other failures, then dead-lettered. Other failures follow the messaging building block's policy.
    /// </summary>
    /// <param name="chain">The handler chain.</param>
    public static void Configure(HandlerChain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);

        chain.OnException<DbUpdateException>(exception => exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            .RetryWithCooldown(LostRaceRetryDelays)
            .Then.MoveToErrorQueue();
    }

    /// <summary>Handles <c>alert-raised</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="notifier">Creates the notifications.</param>
    /// <param name="clock">The clock, at the database's precision.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The messages to cascade.</returns>
    public static Task<OutgoingMessages> HandleAsync(
        Alerts.AlertRaised message,
        NotificationsDbContext db,
        AlertNotifier notifier,
        TimeProvider clock,
        ILogger<AlertEventsHandler> logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var trigger = new AlertTrigger(
            NotificationKind.AlertRaised,
            message.AlertId,
            message.CaseId,
            ToDomain(message.Severity),
            ToDomain(message.AlertType),
            message.RuleCode,
            message.RaisedAt);
        return NotifyAsync(trigger, db, notifier, clock, logger, cancellationToken);
    }

    /// <summary>Handles <c>alert-escalated</c>.</summary>
    /// <param name="message">The event.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="notifier">Creates the notifications.</param>
    /// <param name="clock">The clock, at the database's precision.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The messages to cascade.</returns>
    public static Task<OutgoingMessages> HandleAsync(
        Alerts.AlertEscalated message,
        NotificationsDbContext db,
        AlertNotifier notifier,
        TimeProvider clock,
        ILogger<AlertEventsHandler> logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var trigger = new AlertTrigger(
            NotificationKind.AlertEscalated,
            message.AlertId,
            message.CaseId,
            ToDomain(message.Severity),
            ToDomain(message.AlertType),
            message.RuleCode,
            message.EscalatedAt);
        return NotifyAsync(trigger, db, notifier, clock, logger, cancellationToken);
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

    private static async Task<OutgoingMessages> NotifyAsync(
        AlertTrigger trigger,
        NotificationsDbContext db,
        AlertNotifier notifier,
        TimeProvider clock,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(clock);

        using var activity = NotificationsTelemetry.ActivitySource.StartActivity("Notify" + trigger.Kind);
        activity?.SetTag(NotificationsTelemetry.AlertIdAttribute, trigger.AlertId);
        activity?.SetTag(NotificationsTelemetry.CaseIdAttribute, trigger.CaseId);

        var outcome = await notifier.NotifyAsync(db, trigger, clock.GetUtcNow(), cancellationToken);
        if (outcome.Error is { } error)
        {
            var reason = error is DomainError.ValidationFailed refused ? $"{refused.Field}: {refused.Problem}" : error.GetType().Name;
            activity?.SetStatus(ActivityStatusCode.Error, reason);
            throw new NonTransientMessageException($"{trigger.Kind.TemplateCode()} for alert {trigger.AlertId} cannot be notified ({reason})");
        }

        activity?.SetTag(NotificationsTelemetry.NotificationCountAttribute, outcome.Created.Count);
        LogNotified(logger, outcome.Created.Count, outcome.Skipped, trigger.Kind, trigger.AlertId, trigger.CaseId);
        return outcome.Outgoing;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Created {Created} notifications ({Skipped} existed already) for {Kind} of alert {AlertId} of case {CaseId}.")]
    private static partial void LogNotified(ILogger logger, int created, int skipped, NotificationKind kind, Guid alertId, Guid caseId);
}
