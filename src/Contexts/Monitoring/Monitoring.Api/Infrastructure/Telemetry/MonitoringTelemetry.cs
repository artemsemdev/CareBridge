using System.Diagnostics;
using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;

namespace Monitoring.Api.Infrastructure.Telemetry;

/// <summary>
/// The context's telemetry names. The <see cref="ActivitySource"/> and the meter are both named
/// <c>CareBridge.Monitoring</c>, so ServiceDefaults exports them through its <c>CareBridge.*</c> wildcards without any
/// registration (docs/developer/observability.md).
/// </summary>
internal static class MonitoringTelemetry
{
    /// <summary>The name of the context's <see cref="ActivitySource"/> and meter.</summary>
    public const string Name = "CareBridge.Monitoring";

    /// <summary>The span attribute that carries the case's id. Ids are allowed in spans, never in metric tags.</summary>
    public const string CaseIdAttribute = "carebridge.case.id";

    /// <summary>The span attribute that carries the id of a recorded observation.</summary>
    public const string ObservationIdAttribute = "carebridge.observation.id";

    /// <summary>The span attribute that carries the number of observations a batch recorded.</summary>
    public const string ObservationCountAttribute = "carebridge.observations.count";

    /// <summary>The span attribute that carries the number of rule hits an evaluation produced.</summary>
    public const string RuleHitCountAttribute = "carebridge.rule_hits.count";

    /// <summary>The span attribute that carries the number of alerts an evaluation raised.</summary>
    public const string AlertsRaisedAttribute = "carebridge.alerts.count";

    /// <summary>The span attribute that carries the id of an alert.</summary>
    public const string AlertIdAttribute = "carebridge.alert.id";

    /// <summary>The span attribute that carries the id of a care-plan milestone (care-management's id).</summary>
    public const string MilestoneIdAttribute = "carebridge.milestone.id";

    /// <summary>Gets the context's spans: one per use case that is worth its own span in a trace.</summary>
    public static ActivitySource ActivitySource { get; } = new(Name);
}

/// <summary>
/// The context's domain metrics on the <c>CareBridge.Monitoring</c> meter. Instruments follow the metric conventions
/// (<c>carebridge.&lt;things&gt;.&lt;what happened&gt;</c>, UCUM units, bounded tag values), which
/// <see cref="CareBridgeMeterExtensions"/> checks when the meter is created. Readings are never a tag.
/// </summary>
/// <remarks>
/// Public, like every type in a Wolverine handler's signature: Wolverine compiles the code that calls a handler into
/// another assembly.
/// </remarks>
public sealed class MonitoringMetrics
{
    /// <summary>The counter of recorded observations, tagged with their source (manual entry or device feed).</summary>
    public const string ObservationsRecorded = "carebridge.observations.recorded";

    /// <summary>The counter of rule hits handed to the alert port, tagged with the kind of rule and the severity.</summary>
    public const string RuleHitsRecorded = "carebridge.rule_hits.recorded";

    /// <summary>The counter of rule hits that raised no alert, tagged with the outcome: a repeat or a duplicate.</summary>
    public const string RuleHitsDeduplicated = "carebridge.rule_hits.deduplicated";

    /// <summary>The counter of raised alerts, tagged with the alert type and the severity.</summary>
    public const string AlertsRaised = "carebridge.alerts.raised";

    /// <summary>The counter of alert lifecycle changes, tagged with the action: acknowledge, resolve or escalate.</summary>
    public const string AlertsTransitioned = "carebridge.alerts.transitioned";

    private static readonly MetricTagKey SourceTag = MetricTagKey.Create("carebridge.observation.source");

    private static readonly MetricTagKey RuleKindTag = MetricTagKey.Create("carebridge.rule.kind");

    private static readonly MetricTagKey SeverityTag = MetricTagKey.Create("carebridge.rule_hit.severity");

    private static readonly MetricTagKey DeduplicationTag = MetricTagKey.Create("carebridge.deduplication.outcome");

    private static readonly MetricTagKey AlertTypeTag = MetricTagKey.Create("carebridge.alert.type");

    private static readonly MetricTagKey AlertSeverityTag = MetricTagKey.Create("carebridge.alert.severity");

    private static readonly MetricTagKey AlertActionTag = MetricTagKey.Create("carebridge.alert.action");

    private readonly Counter<long> _observationsRecorded;

    private readonly Counter<long> _ruleHitsRecorded;

    private readonly Counter<long> _ruleHitsDeduplicated;

    private readonly Counter<long> _alertsRaised;

    private readonly Counter<long> _alertsTransitioned;

    /// <summary>Initializes a new instance of the <see cref="MonitoringMetrics"/> class.</summary>
    /// <param name="meterFactory">The meter factory.</param>
    public MonitoringMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.CreateCareBridgeMeter(MonitoringTelemetry.Name);
        _observationsRecorded = meter.CreateCareBridgeCounter(
            ObservationsRecorded,
            "{observation}",
            "Observations recorded, by source: manual entry or a device feed.");
        _ruleHitsRecorded = meter.CreateCareBridgeCounter(
            RuleHitsRecorded,
            "{hit}",
            "Rule hits recorded, by kind of rule (threshold or trend) and severity.");
        _ruleHitsDeduplicated = meter.CreateCareBridgeCounter(
            RuleHitsDeduplicated,
            "{hit}",
            "Rule hits that raised no alert: counted as a repeat of an open alert, or a duplicate of a hit already held.");
        _alertsRaised = meter.CreateCareBridgeCounter(
            AlertsRaised,
            "{alert}",
            "Alerts raised, by type (threshold, trend, missed milestone) and severity.");
        _alertsTransitioned = meter.CreateCareBridgeCounter(
            AlertsTransitioned,
            "{alert}",
            "Alert lifecycle changes, by action: acknowledge, resolve or escalate.");
    }

    /// <summary>Records stored observations, after their transaction committed.</summary>
    /// <param name="observations">The observations.</param>
    public void Recorded(IEnumerable<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(observations);

        foreach (var bySource in observations.GroupBy(observation => observation.Source))
        {
            _observationsRecorded.Add(bySource.Count(), SourceTag.With(bySource.Key));
        }
    }

    /// <summary>Records rule hits handed to the alert port.</summary>
    /// <param name="hits">The hits.</param>
    public void HitsRecorded(IEnumerable<RuleHit> hits)
    {
        ArgumentNullException.ThrowIfNull(hits);

        foreach (var group in hits.GroupBy(hit => (hit.Rule.Kind, hit.Severity)))
        {
            _ruleHitsRecorded.Add(group.Count(), RuleKindTag.With(group.Key.Kind), SeverityTag.With(group.Key.Severity));
        }
    }

    /// <summary>Records rule hits that raised no alert, after their transaction committed.</summary>
    /// <param name="outcome">What de-duplication decided.</param>
    /// <param name="count">How many hits.</param>
    public void HitsDeduplicated(DeduplicationOutcome outcome, int count)
    {
        if (count > 0)
        {
            _ruleHitsDeduplicated.Add(count, DeduplicationTag.With(outcome));
        }
    }

    /// <summary>Records raised alerts, after their transaction committed.</summary>
    /// <param name="alerts">The alerts.</param>
    public void Raised(IEnumerable<Alert> alerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);

        foreach (var group in alerts.GroupBy(alert => (alert.Type, alert.Severity)))
        {
            _alertsRaised.Add(group.Count(), AlertTypeTag.With(group.Key.Type), AlertSeverityTag.With(group.Key.Severity));
        }
    }

    /// <summary>Records an alert lifecycle change, after its transaction committed.</summary>
    /// <param name="action">The action.</param>
    public void Transitioned(AlertAction action) => _alertsTransitioned.Add(1, AlertActionTag.With(action));
}

/// <summary>What de-duplication did with a rule hit that raised no alert (<c>carebridge.rule_hits.deduplicated</c>).</summary>
public enum DeduplicationOutcome
{
    /// <summary>Counted as a repeat of the case's open alert of the rule.</summary>
    Repeat,

    /// <summary>An alert already held the hit's observation: a retried or re-reported hit.</summary>
    Duplicate,
}
