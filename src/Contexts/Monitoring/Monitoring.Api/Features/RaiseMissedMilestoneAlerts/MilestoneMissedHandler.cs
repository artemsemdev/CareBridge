using CareBridge.BuildingBlocks.Messaging;
using CareManagement.Contracts;
using Microsoft.EntityFrameworkCore;
using Monitoring.Api.Features.EvaluateRules;
using Monitoring.Api.Features.RaiseAlerts;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Common;
using Npgsql;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Runtime.Handlers;

namespace Monitoring.Api.Features.RaiseMissedMilestoneAlerts;

/// <summary>
/// Handles care-management's <see cref="MilestoneMissed"/> (monitoring's subscription on
/// <c>carebridge.care-management.milestone-missed.v1</c>, #71): raises a <c>missedMilestone</c> alert for the milestone
/// through <see cref="MissedMilestoneAlerting"/>, presented by <see cref="MissedMilestoneAlertPolicy"/> (High, with the
/// milestone's code and dates), and cascades its <c>alert-raised</c>.
/// </summary>
/// <remarks>
/// <para>
/// Care-management owns the plan and decides when a milestone is missed (its milestone scheduler, #64); monitoring runs
/// no due-date scheduler of its own and keeps no projection: the event carries everything the alert needs.
/// </para>
/// <para>
/// <b>At most one alert per milestone.</b> The durable inbox discards a redelivery of the same message id. A copy with a
/// new id (a producer that published twice) finds the milestone's alert, in any status, and raises nothing. Two copies
/// handled at once both decide to raise, but the unique index <c>ux_alerts_milestone_id</c> lets only one commit: the
/// loser's transaction (alert, event and inbox row) rolls back, and <see cref="Configure"/> retries it within
/// milliseconds; the retry finds the winner's alert.
/// </para>
/// <para>
/// <b>Refused events.</b> An event the alert cannot be raised from (an empty case or milestone id) breaks the producer's
/// contract and can never succeed: it is dead-lettered at once (<see cref="NonTransientMessageException"/>).
/// </para>
/// <para>
/// A Wolverine message handler. It is public, like every type in its signature, because Wolverine compiles the code that
/// calls it into another assembly. Taking the <see cref="MonitoringDbContext"/> makes Wolverine run it in one transaction
/// with the inbox and the outbox, so the alert, its <c>alert-raised</c> and the handled message commit together.
/// </para>
/// </remarks>
public sealed partial class MilestoneMissedHandler
{
    /// <summary>
    /// Wolverine calls this when it builds the handler: a lost race for the milestone's alert (a unique violation on
    /// <c>ux_alerts_milestone_id</c>) is retried sooner and more often than other failures, like a lost race of rule
    /// evaluation (<see cref="EvaluateObservationRulesHandler.LostRaceRetryDelays"/>), then dead-lettered. Other failures
    /// follow the messaging building block's policy.
    /// </summary>
    /// <param name="chain">The handler chain.</param>
    public static void Configure(HandlerChain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);

        chain.OnException<DbUpdateException>(exception => exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            .RetryWithCooldown(EvaluateObservationRulesHandler.LostRaceRetryDelays)
            .Then.MoveToErrorQueue();
    }

    /// <summary>Handles the event.</summary>
    /// <param name="message">The event.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="alerting">Raises the alert, at most once per milestone.</param>
    /// <param name="clock">The clock, at the database's precision: the alert's raised time.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The messages to cascade: <c>alert-raised</c>, or none when the milestone has its alert already.</returns>
    public static async Task<OutgoingMessages> HandleAsync(
        MilestoneMissed message,
        MonitoringDbContext db,
        MissedMilestoneAlerting alerting,
        TimeProvider clock,
        ILogger<MilestoneMissedHandler> logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(alerting);
        ArgumentNullException.ThrowIfNull(clock);

        using var activity = MonitoringTelemetry.ActivitySource.StartActivity("RaiseMissedMilestoneAlert");
        activity?.SetTag(MonitoringTelemetry.CaseIdAttribute, message.CaseId);
        activity?.SetTag(MonitoringTelemetry.MilestoneIdAttribute, message.MilestoneId);

        var missed = new MissedMilestone(
            message.CaseId,
            message.MilestoneId,
            MissedMilestoneAlertPolicy.Severity,
            MissedMilestoneAlertPolicy.Title(message.MilestoneCode),
            MissedMilestoneAlertPolicy.Description(message.MilestoneCode, message.DueOn, message.MissedAt));

        var outcome = await alerting.RaiseAsync(db, missed, clock.GetUtcNow(), cancellationToken);
        if (outcome.Error is { } error)
        {
            var reason = error is DomainError.ValidationFailed refused ? $"{refused.Field}: {refused.Problem}" : error.GetType().Name;
            throw new NonTransientMessageException($"milestone-missed for milestone {message.MilestoneId} cannot raise an alert ({reason})");
        }

        activity?.SetTag(MonitoringTelemetry.AlertIdAttribute, outcome.AlertId);
        activity?.SetTag(MonitoringTelemetry.AlertsRaisedAttribute, outcome.Raised ? 1 : 0);
        if (outcome.Raised)
        {
            LogRaised(logger, outcome.AlertId, message.MilestoneId, message.MilestoneCode, message.CaseId);
        }
        else
        {
            LogAlreadyRaised(logger, message.MilestoneId, outcome.AlertId);
        }

        return outcome.Outgoing;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Raised alert {AlertId} for missed milestone {MilestoneId} ({MilestoneCode}) of case {CaseId}.")]
    private static partial void LogRaised(ILogger logger, Guid? alertId, Guid milestoneId, string milestoneCode, Guid caseId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Milestone {MilestoneId} has its alert {AlertId} already; nothing changed.")]
    private static partial void LogAlreadyRaised(ILogger logger, Guid milestoneId, Guid? alertId);
}
