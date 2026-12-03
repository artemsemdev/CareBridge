using CareBridge.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Monitoring.Api.Features.RaiseAlerts;
using Monitoring.Api.Features.Shared;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Common;

namespace Monitoring.Api.Features.EscalateAlerts;

/// <summary>
/// Escalates one alert at an explicit instant: loads it, asks the aggregate (<see cref="Alert.Escalate"/>), and saves the
/// escalation with its <c>alert-escalated</c> event in one transaction through the outbox. <see cref="EscalateAlertHandler"/>
/// runs it with the host's clock when the scheduled <see cref="EscalateAlert"/> is due; the tests run it with a fake one.
/// </summary>
/// <remarks>
/// <para>
/// <b>Idempotent.</b> An alert that was escalated, acknowledged or resolved in the meantime is left as it is and nothing
/// is published, so a redelivered or late message does no harm. An alert that no longer exists is logged and dropped.
/// </para>
/// <para>
/// <b>Concurrency.</b> The alert is saved under its <c>xmin</c>. If someone acknowledges it between the load and the
/// save, the save throws <see cref="DbUpdateConcurrencyException"/> and nothing is saved; the messaging error policy
/// retries the message, and the retry finds the alert acknowledged.
/// </para>
/// </remarks>
internal sealed partial class AlertEscalator(
    MonitoringDbContext db,
    IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork,
    IOptions<AlertOptions> options,
    MonitoringMetrics metrics,
    ILogger<AlertEscalator> logger)
{
    /// <summary>Escalates the alert if it is still due.</summary>
    /// <param name="alertId">The alert.</param>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>What happened.</returns>
    public async Task<EscalationOutcome> EscalateAsync(Guid alertId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        using var activity = MonitoringTelemetry.ActivitySource.StartActivity("EscalateAlert");
        activity?.SetTag(MonitoringTelemetry.AlertIdAttribute, alertId);

        var alert = await db.Alerts.SingleOrDefaultAsync(candidate => candidate.Id == alertId, cancellationToken);
        if (alert is null)
        {
            LogUnknownAlert(alertId);
            return EscalationOutcome.Unchanged;
        }

        switch (alert.Escalate(options.Value.CriticalAcknowledgementSla, now))
        {
            case EscalationRecorded:
                await events.PublishAllAsync(IntegrationEventMapper.MapAlert(alert, alert.DequeueDomainEvents()), cancellationToken);
                await unitOfWork.CommitAsync(cancellationToken);
                metrics.Transitioned(AlertAction.Escalate);
                LogEscalated(alertId, alert.CaseId);
                return EscalationOutcome.Escalated;

            case EscalationNotDue notDue:
                return EscalationOutcome.NotDue(notDue.DueAt);

            case AlreadyEscalated:
                return EscalationOutcome.Unchanged;

            case DomainError:
                // Acknowledged or resolved in time, or not Critical: nothing to escalate.
                return EscalationOutcome.Unchanged;
        }

        throw new System.Diagnostics.UnreachableException("EscalateResult has four cases.");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Alert {AlertId} is due for escalation but does not exist; the escalation is dropped.")]
    private partial void LogUnknownAlert(Guid alertId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Alert {AlertId} of case {CaseId} was not acknowledged within the SLA and is escalated.")]
    private partial void LogEscalated(Guid alertId, Guid caseId);
}

/// <summary>What <see cref="AlertEscalator.EscalateAsync"/> did.</summary>
/// <param name="Kind">The outcome.</param>
/// <param name="DueAt">When the alert becomes due, for <see cref="EscalationOutcomeKind.NotDue"/>.</param>
internal sealed record EscalationOutcome(EscalationOutcomeKind Kind, DateTimeOffset? DueAt = null)
{
    /// <summary>The alert was escalated and <c>alert-escalated</c> published.</summary>
    public static readonly EscalationOutcome Escalated = new(EscalationOutcomeKind.Escalated);

    /// <summary>Nothing to do: escalated before, acknowledged or resolved, not Critical, or gone.</summary>
    public static readonly EscalationOutcome Unchanged = new(EscalationOutcomeKind.Unchanged);

    /// <summary>The SLA has not passed yet.</summary>
    /// <param name="dueAt">When it does.</param>
    /// <returns>The outcome.</returns>
    public static EscalationOutcome NotDue(DateTimeOffset dueAt) => new(EscalationOutcomeKind.NotDue, dueAt);
}

/// <summary>The kinds of <see cref="EscalationOutcome"/>.</summary>
internal enum EscalationOutcomeKind
{
    /// <summary>Escalated.</summary>
    Escalated,

    /// <summary>Nothing to do.</summary>
    Unchanged,

    /// <summary>Not due yet.</summary>
    NotDue,
}
