using Monitoring.Api.Features.EscalateAlerts;
using Monitoring.Domain.Alerts;
using Wolverine;

namespace Monitoring.Api.Features.Shared;

/// <summary>
/// Stages what a newly raised alert sends, in the Wolverine handler that raised it: its <c>alert-raised</c> integration
/// event and, for a Critical alert, its escalation (<see cref="EscalateAlert"/>), scheduled on the durable local queue for
/// the raised time plus the SLA. The handler returns the messages, so Wolverine commits them in its transaction with the
/// alert: an alert that is not stored sends nothing, and a stored Critical alert always has its escalation scheduled.
/// </summary>
/// <remarks>
/// Rule hits raise alerts here (<see cref="RaiseAlerts.RuleHitAlerting"/>); #71's handler of care-management's
/// <c>milestone-missed</c> raises missed-milestone alerts the same way (<see cref="RaiseAlerts.MissedMilestoneAlerting"/>).
/// </remarks>
internal static class AlertOutbox
{
    /// <summary>Stages a raised alert's integration events and, when it is Critical, its escalation.</summary>
    /// <param name="alert">The alert, just raised; its domain events are dequeued.</param>
    /// <param name="acknowledgementSla">How long a Critical alert may stay unacknowledged.</param>
    /// <param name="outgoing">The handler's outgoing messages.</param>
    public static void StageRaised(Alert alert, TimeSpan acknowledgementSla, OutgoingMessages outgoing)
    {
        ArgumentNullException.ThrowIfNull(alert);
        ArgumentNullException.ThrowIfNull(outgoing);

        foreach (var integrationEvent in IntegrationEventMapper.MapAlert(alert, alert.DequeueDomainEvents()))
        {
            outgoing.Add(integrationEvent);
        }

        if (alert.EscalationDueAt(acknowledgementSla) is { } dueAt)
        {
            outgoing.Schedule(new EscalateAlert(alert.Id), dueAt);
        }
    }
}
