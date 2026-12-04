using CareBridge.BuildingBlocks.Messaging;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Api.Infrastructure.Telemetry;
using Coordination.Domain.CareTasks;
using Coordination.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Runtime.Handlers;
using Published = Monitoring.Contracts;

namespace Coordination.Api.Features.CreateAlertTasks;

/// <summary>
/// Handles monitoring's <see cref="Published.AlertRaised"/> (coordination's subscription on
/// <c>carebridge.monitoring.alert-raised.v1</c>, #77): creates the alert's follow-up task through
/// <see cref="AlertTaskCreation"/> and cascades its <c>task-created</c>. A missed-milestone alert's task carries the
/// milestone id, so completing it completes the milestone in care-management (ADR-014: no HTTP lookup).
/// </summary>
/// <remarks>
/// <para>
/// <b>Exactly one task per alert.</b> The durable inbox discards a redelivery of the same message id. A copy with a new id
/// finds the alert's task and creates nothing. Two copies handled at once both decide to create, but the unique index
/// <c>ux_care_tasks_alert_id</c> lets only one commit: the loser's transaction (task, event and inbox row) rolls back, and
/// <see cref="Configure"/> retries it within milliseconds; the retry finds the winner's task.
/// </para>
/// <para>
/// <b>Other alert events.</b> Coordination consumes <c>alert-raised</c> only. Resolving an alert does not close its task:
/// the task records the follow-up with the patient, which a resolved reading does not make unnecessary, and the
/// coordinator cancels a task that is no longer needed.
/// </para>
/// <para>
/// <b>Refused events.</b> An event no task can be created from (an empty id, an unknown type or severity, a
/// missed-milestone alert without its milestone) breaks the producer's contract and can never succeed: it is dead-lettered
/// at once (<see cref="NonTransientMessageException"/>).
/// </para>
/// <para>
/// A Wolverine message handler. It is public, like every type in its signature, because Wolverine compiles the code that
/// calls it into another assembly. Taking the <see cref="CoordinationDbContext"/> makes Wolverine run it in one transaction
/// with the inbox and the outbox.
/// </para>
/// </remarks>
public sealed partial class AlertRaisedHandler
{
    /// <summary>
    /// The pauses before each retry of a delivery that lost the race for the alert's task: short and many, because a lost
    /// race means another delivery of the same alert committed, so the next attempt finds its task.
    /// </summary>
    public static readonly TimeSpan[] LostRaceRetryDelays =
    [
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(200),
        TimeSpan.FromMilliseconds(400),
        TimeSpan.FromMilliseconds(800),
        TimeSpan.FromSeconds(1.5),
    ];

    /// <summary>
    /// Wolverine calls this when it builds the handler: a lost race for the alert's task (a unique violation on
    /// <c>ux_care_tasks_alert_id</c>) is retried sooner and more often than other failures, then dead-lettered. Other
    /// failures follow the messaging building block's policy.
    /// </summary>
    /// <param name="chain">The handler chain.</param>
    public static void Configure(HandlerChain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);

        chain.OnException<DbUpdateException>(exception => exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            .RetryWithCooldown(LostRaceRetryDelays)
            .Then.MoveToErrorQueue();
    }

    /// <summary>Handles the event.</summary>
    /// <param name="message">The event.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="creation">Creates the task, at most once per alert.</param>
    /// <param name="clock">The clock, at the database's precision: the task's creation time.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The messages to cascade: <c>task-created</c>, or none.</returns>
    public static async Task<OutgoingMessages> HandleAsync(
        Published.AlertRaised message,
        CoordinationDbContext db,
        AlertTaskCreation creation,
        TimeProvider clock,
        ILogger<AlertRaisedHandler> logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(creation);
        ArgumentNullException.ThrowIfNull(clock);

        using var activity = CoordinationTelemetry.ActivitySource.StartActivity("CreateAlertTask");
        activity?.SetTag(CoordinationTelemetry.CaseIdAttribute, message.CaseId);
        activity?.SetTag(CoordinationTelemetry.AlertIdAttribute, message.AlertId);

        if (ToSourceAlert(message) is not { } alert)
        {
            throw new NonTransientMessageException(
                $"alert-raised for alert {message.AlertId} cannot create a task (alertType or severity has no task mapping)");
        }

        var outcome = await creation.CreateAsync(db, alert, clock.GetUtcNow(), cancellationToken);
        activity?.SetTag(CoordinationTelemetry.TaskIdAttribute, outcome.TaskId);
        activity?.SetTag(CoordinationTelemetry.TasksCreatedAttribute, outcome.Decision == AlertTaskDecision.Created ? 1 : 0);
        switch (outcome.Decision)
        {
            case AlertTaskDecision.Created:
                LogCreated(logger, outcome.TaskId, message.AlertId, message.AlertType, message.Severity, message.CaseId);
                break;
            case AlertTaskDecision.AlreadyCreated:
                LogAlreadyCreated(logger, message.AlertId, outcome.TaskId);
                break;
            case AlertTaskDecision.BelowMinimumSeverity:
                LogBelowMinimum(logger, message.AlertId, message.Severity);
                break;
            default:
                var reason = outcome.Error is DomainError.ValidationFailed refused ? $"{refused.Field}: {refused.Problem}" : outcome.Error?.GetType().Name;
                throw new NonTransientMessageException($"alert-raised for alert {message.AlertId} cannot create a task ({reason})");
        }

        return outcome.Outgoing;
    }

    /// <summary>Maps the event to the domain's alert, or <see langword="null"/> for a type or severity it does not know.</summary>
    /// <param name="message">The event.</param>
    /// <returns>The alert, or <see langword="null"/>.</returns>
    public static SourceAlert? ToSourceAlert(Published.AlertRaised message)
    {
        ArgumentNullException.ThrowIfNull(message);

        AlertKind? kind = message.AlertType switch
        {
            Published.AlertType.Threshold => AlertKind.Threshold,
            Published.AlertType.Trend => AlertKind.Trend,
            Published.AlertType.MissedMilestone => AlertKind.MissedMilestone,
            _ => null,
        };
        AlertSeverity? severity = message.Severity switch
        {
            Published.AlertSeverity.Low => AlertSeverity.Low,
            Published.AlertSeverity.Medium => AlertSeverity.Medium,
            Published.AlertSeverity.High => AlertSeverity.High,
            Published.AlertSeverity.Critical => AlertSeverity.Critical,
            _ => null,
        };

        return kind is { } k && severity is { } s
            ? new SourceAlert(message.AlertId, message.CaseId, k, s, message.RaisedAt, message.RuleCode, message.MilestoneId)
            : null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Created task {TaskId} for alert {AlertId} ({AlertType}, {Severity}) of case {CaseId}.")]
    private static partial void LogCreated(ILogger logger, Guid? taskId, Guid alertId, Published.AlertType alertType, Published.AlertSeverity severity, Guid caseId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Alert {AlertId} has its task {TaskId} already; nothing changed.")]
    private static partial void LogAlreadyCreated(ILogger logger, Guid alertId, Guid? taskId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Alert {AlertId} is {Severity}, below the minimum severity for a task; no task created.")]
    private static partial void LogBelowMinimum(ILogger logger, Guid alertId, Published.AlertSeverity severity);
}
