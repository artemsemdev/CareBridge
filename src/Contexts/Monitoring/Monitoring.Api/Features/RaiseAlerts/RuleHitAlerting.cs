using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Monitoring.Api.Features.EvaluateRules;
using Monitoring.Api.Features.Shared;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Rules;
using Npgsql;
using Wolverine;

namespace Monitoring.Api.Features.RaiseAlerts;

/// <summary>
/// The <see cref="IRuleHitHandler"/> of the alert lifecycle (#72): turns the hits of one evaluation into alerts, with
/// de-duplication (<see cref="AlertDeduplication"/>), on the evaluation handler's context and in its transaction.
/// </summary>
/// <remarks>
/// <para>
/// For the hits' cases and rules it loads the current alerts (the ones that absorb repeats) and which of the hits'
/// observations an alert already holds, then decides every hit in a fixed order: by case and rule, the most severe first,
/// then the oldest anchor. So a batch with several abnormal readings of one rule raises one alert at the highest severity
/// and counts the rest as repeats, whatever order the readings came in. A new alert sends <c>alert-raised</c> and, when it
/// is Critical, schedules its escalation (<see cref="AlertOutbox"/>).
/// </para>
/// <para>
/// <b>Race safety.</b> Two evaluations of the same case can run at once (two requests, two replicas). If both decide to
/// raise an alert of the same rule, the unique index on the case and <see cref="Alert.DeduplicationKey"/> lets only one
/// commit; the other's save fails, its transaction rolls back, and the evaluation handler's lost-race policy
/// (<see cref="EvaluateObservationRulesHandler.Configure"/>) runs the evaluation again within milliseconds, which then finds the winner's alert and counts a repeat. Two evaluations that both count a repeat on the same alert
/// meet the alert's <c>xmin</c> instead, with the same outcome.
/// </para>
/// <para>
/// It also keeps the log and the metric of the interim handler of #70: one structured log per hit (ids, codes and the
/// severity, never the title, description or values) and <c>carebridge.rule_hits.recorded</c>.
/// </para>
/// </remarks>
/// <param name="options">The alert settings.</param>
/// <param name="metrics">The context's metrics.</param>
/// <param name="logger">The logger.</param>
public sealed partial class RuleHitAlerting(IOptions<AlertOptions> options, MonitoringMetrics metrics, ILogger<RuleHitAlerting> logger) : IRuleHitHandler
{
    /// <inheritdoc />
    public async Task<OutgoingMessages> HandleAsync(IReadOnlyList<RuleHit> hits, MonitoringDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hits);
        ArgumentNullException.ThrowIfNull(db);

        LogHits(hits);
        metrics.HitsRecorded(hits);

        var settings = options.Value;
        var current = await LoadCurrentAlertsAsync(db, hits, cancellationToken);
        var alerted = await LoadAlertedObservationsAsync(db, hits, cancellationToken);

        var raised = new List<Alert>();
        var (repeats, duplicates) = (0, 0);
        foreach (var hit in InDecisionOrder(hits))
        {
            var key = (hit.CaseId, hit.Rule.Id);
            var alreadyAlerted = !alerted.Add((hit.CaseId, hit.Rule.Id, hit.ObservationId));
            switch (AlertDeduplication.Decide(hit, current.GetValueOrDefault(key), alreadyAlerted, settings.DeduplicationWindow))
            {
                case RaiseNewAlert raise:
                    raise.Supersedes?.StopDeduplicating();
                    var alert = Alert.Raise(hit);
                    db.Alerts.Add(alert);
                    current[key] = alert;
                    raised.Add(alert);
                    LogRaised(alert.Id, hit.Rule.Id, hit.Severity, hit.CaseId, raise.Reason);
                    break;

                case RepeatOfAlert repeat:
                    _ = repeat.Alert.RecordRepeat(hit);
                    repeats++;
                    break;

                case DuplicateHit:
                    duplicates++;
                    break;
            }
        }

        var outgoing = new OutgoingMessages();
        foreach (var alert in raised)
        {
            AlertOutbox.StageRaised(alert, settings.CriticalAcknowledgementSla, outgoing);
        }

        try
        {
            // Saved here, inside the handler's transaction, so a lost race fails before the metrics count anything; the
            // transactional middleware commits the transaction with the cascaded messages and the inbox row.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            LogLostRace(hits.Count);
            throw;
        }

        metrics.Raised(raised);
        metrics.HitsDeduplicated(DeduplicationOutcome.Repeat, repeats);
        metrics.HitsDeduplicated(DeduplicationOutcome.Duplicate, duplicates);
        System.Diagnostics.Activity.Current?.SetTag(MonitoringTelemetry.AlertsRaisedAttribute, raised.Count);
        return outgoing;
    }

    /// <summary>The order hits are decided in: by case and rule, the most severe first, then the oldest anchor.</summary>
    private static IEnumerable<RuleHit> InDecisionOrder(IReadOnlyList<RuleHit> hits) =>
        hits.OrderBy(hit => hit.CaseId)
            .ThenBy(hit => hit.Rule.Id, StringComparer.Ordinal)
            .ThenByDescending(hit => hit.Severity)
            .ThenBy(hit => hit.Evidence.Readings[^1].EffectiveAt)
            .ThenBy(hit => hit.ObservationId);

    /// <summary>Loads, tracked, the alerts that currently absorb the hits' rules for the hits' cases.</summary>
    private static async Task<Dictionary<(Guid CaseId, string RuleId), Alert>> LoadCurrentAlertsAsync(
        MonitoringDbContext db,
        IReadOnlyList<RuleHit> hits,
        CancellationToken cancellationToken)
    {
        Guid[] caseIds = [.. hits.Select(hit => hit.CaseId).Distinct()];
        string[] ruleIds = [.. hits.Select(hit => hit.Rule.Id).Distinct(StringComparer.Ordinal)];
        var alerts = await db.Alerts
            .Where(alert => caseIds.Contains(alert.CaseId) && alert.DeduplicationKey != null && ruleIds.Contains(alert.DeduplicationKey))
            .ToListAsync(cancellationToken);
        return alerts.ToDictionary(alert => (alert.CaseId, alert.DeduplicationKey!));
    }

    /// <summary>Loads which of the hits' observations an alert of the same case and rule already holds, current or not.</summary>
    private static async Task<HashSet<(Guid CaseId, string RuleId, Guid ObservationId)>> LoadAlertedObservationsAsync(
        MonitoringDbContext db,
        IReadOnlyList<RuleHit> hits,
        CancellationToken cancellationToken)
    {
        Guid[] caseIds = [.. hits.Select(hit => hit.CaseId).Distinct()];
        string[] ruleIds = [.. hits.Select(hit => hit.Rule.Id).Distinct(StringComparer.Ordinal)];
        Guid[] observationIds = [.. hits.Select(hit => hit.ObservationId).Distinct()];
        var holders = await db.Alerts
            .AsNoTracking()
            .Where(alert => caseIds.Contains(alert.CaseId)
                && alert.RuleId != null
                && ruleIds.Contains(alert.RuleId)
                && alert.ObservationIds.Any(id => observationIds.Contains(id)))
            .Select(alert => new { alert.CaseId, RuleId = alert.RuleId!, alert.ObservationIds })
            .ToListAsync(cancellationToken);

        var wanted = observationIds.ToHashSet();
        return
        [
            .. holders.SelectMany(holder => holder.ObservationIds
                .Where(wanted.Contains)
                .Select(observationId => (holder.CaseId, holder.RuleId, observationId))),
        ];
    }

    private void LogHits(IReadOnlyList<RuleHit> hits)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        foreach (var hit in hits)
        {
            var evidence = string.Join(',', hit.Evidence.Readings.Select(reading => reading.ObservationId));
            LogHit(hit.Rule.Id, hit.Rule.Version, hit.Severity, hit.Rule.Kind, hit.ObservationType.Code, hit.CaseId, hit.ObservationId, evidence);
        }
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Rule {RuleId} v{RuleVersion} hit: {Severity} {RuleKind} on {ObservationCode} for case {CaseId}, observation {ObservationId} (evidence {EvidenceObservationIds})")]
    private partial void LogHit(
        string ruleId,
        int ruleVersion,
        Severity severity,
        RuleKind ruleKind,
        string observationCode,
        Guid caseId,
        Guid observationId,
        string evidenceObservationIds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Raised alert {AlertId}: rule {RuleId}, {Severity}, case {CaseId} ({Reason}).")]
    private partial void LogRaised(Guid alertId, string ruleId, Severity severity, Guid caseId, RaiseReason reason);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Another evaluation raised an alert of the same case and rule first; the evaluation of {HitCount} hit(s) is rolled back and retried.")]
    private partial void LogLostRace(int hitCount);
}
