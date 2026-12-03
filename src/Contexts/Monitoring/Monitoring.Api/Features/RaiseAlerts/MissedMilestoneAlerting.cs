using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Monitoring.Api.Features.Shared;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Common;
using Monitoring.Domain.Rules;
using Wolverine;

namespace Monitoring.Api.Features.RaiseAlerts;

/// <summary>
/// Raises the alert for a missed care-plan milestone, at most once per milestone: the entry point #71's handler of
/// care-management's <c>milestone-missed</c> calls, on its own Wolverine handler's context and in its transaction, like
/// <see cref="RuleHitAlerting"/>. The alert sends <c>alert-raised</c> with the milestone id and, when it is Critical,
/// schedules its escalation (<see cref="AlertOutbox"/>).
/// </summary>
/// <remarks>
/// <b>De-duplication</b> is the milestone id: an alert that already names the milestone, in any status, means the event
/// was delivered before (or published twice), and nothing changes. The unique index on <c>alerts.milestone_id</c> makes
/// it race-safe: of two concurrent deliveries one commits, the other's save fails and its retry finds the alert.
/// </remarks>
/// <param name="options">The alert settings.</param>
/// <param name="metrics">The context's metrics.</param>
public sealed class MissedMilestoneAlerting(IOptions<AlertOptions> options, MonitoringMetrics metrics)
{
    /// <summary>Raises the alert unless the milestone already has one.</summary>
    /// <param name="db">The handler's context, in its transaction.</param>
    /// <param name="missed">The missed milestone and how to present it.</param>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>What happened, and the messages to cascade (none unless an alert was raised).</returns>
    public async Task<MissedMilestoneOutcome> RaiseAsync(
        MonitoringDbContext db,
        MissedMilestone missed,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(missed);

        var outgoing = new OutgoingMessages();
        var existing = await db.Alerts.AsNoTracking()
            .Where(alert => alert.MilestoneId == missed.MilestoneId)
            .Select(alert => (Guid?)alert.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (existing is { } existingId)
        {
            return new MissedMilestoneOutcome(existingId, Raised: false, Error: null, outgoing);
        }

        switch (Alert.RaiseForMissedMilestone(missed.CaseId, missed.MilestoneId, missed.Severity, missed.Title, missed.Description, now))
        {
            case Alert alert:
                db.Alerts.Add(alert);
                AlertOutbox.StageRaised(alert, options.Value.CriticalAcknowledgementSla, outgoing);
                await db.SaveChangesAsync(cancellationToken);
                metrics.Raised([alert]);
                return new MissedMilestoneOutcome(alert.Id, Raised: true, Error: null, outgoing);

            case DomainError error:
                return new MissedMilestoneOutcome(null, Raised: false, error, outgoing);
        }

        throw new System.Diagnostics.UnreachableException("Result<Alert> has two cases.");
    }
}

/// <summary>A missed care-plan milestone, as the alert presents it.</summary>
/// <param name="CaseId">The case.</param>
/// <param name="MilestoneId">The milestone.</param>
/// <param name="Severity">How urgent it is.</param>
/// <param name="Title">The alert's title, 1 to 200 characters.</param>
/// <param name="Description">The alert's description, at most 1000 characters; may be empty.</param>
public sealed record MissedMilestone(Guid CaseId, Guid MilestoneId, Severity Severity, string Title, string Description);

/// <summary>What <see cref="MissedMilestoneAlerting.RaiseAsync"/> did.</summary>
/// <param name="AlertId">The milestone's alert: the new one, or the one raised before.</param>
/// <param name="Raised">Whether this call raised it.</param>
/// <param name="Error">Why the domain refused the alert, if it did.</param>
/// <param name="Outgoing">The messages to cascade: <c>alert-raised</c> and the escalation, or none.</param>
public sealed record MissedMilestoneOutcome(Guid? AlertId, bool Raised, DomainError? Error, OutgoingMessages Outgoing);
