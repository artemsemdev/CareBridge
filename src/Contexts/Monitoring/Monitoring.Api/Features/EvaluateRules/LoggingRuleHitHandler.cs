using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Rules;

namespace Monitoring.Api.Features.EvaluateRules;

/// <summary>
/// The interim <see cref="IRuleHitHandler"/> until the alert lifecycle (#72): it records each hit in a structured log
/// (the rule, version, severity, kind, case and observation ids) and counts the hits in
/// <c>carebridge.rule_hits.recorded</c>. It keeps nothing, raises no alert and publishes no event.
/// </summary>
/// <remarks>
/// The log names ids, codes and the severity only (observability.md §5): never the hit's title, description or evidence
/// values, which contain the reading. Public, because Wolverine compiles the code that calls the evaluation handler into
/// another assembly and builds this handler there.
/// </remarks>
/// <param name="metrics">The context's metrics.</param>
/// <param name="logger">The logger.</param>
public sealed partial class LoggingRuleHitHandler(MonitoringMetrics metrics, ILogger<LoggingRuleHitHandler> logger) : IRuleHitHandler
{
    /// <inheritdoc />
    public Task HandleAsync(IReadOnlyList<RuleHit> hits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hits);

        foreach (var hit in hits)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                var evidence = string.Join(',', hit.Evidence.Readings.Select(reading => reading.ObservationId));
                LogHit(
                    logger,
                    hit.Rule.Id,
                    hit.Rule.Version,
                    hit.Severity,
                    hit.Rule.Kind,
                    hit.ObservationType.Code,
                    hit.CaseId,
                    hit.ObservationId,
                    evidence);
            }
        }

        metrics.HitsRecorded(hits);
        return Task.CompletedTask;
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Rule {RuleId} v{RuleVersion} hit: {Severity} {RuleKind} on {ObservationCode} for case {CaseId}, observation {ObservationId} (evidence {EvidenceObservationIds})")]
    private static partial void LogHit(
        ILogger logger,
        string ruleId,
        int ruleVersion,
        Severity severity,
        RuleKind ruleKind,
        string observationCode,
        Guid caseId,
        Guid observationId,
        string evidenceObservationIds);
}
