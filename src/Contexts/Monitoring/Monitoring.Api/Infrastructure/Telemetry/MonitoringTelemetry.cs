using System.Diagnostics;
using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;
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

    private static readonly MetricTagKey SourceTag = MetricTagKey.Create("carebridge.observation.source");

    private static readonly MetricTagKey RuleKindTag = MetricTagKey.Create("carebridge.rule.kind");

    private static readonly MetricTagKey SeverityTag = MetricTagKey.Create("carebridge.rule_hit.severity");

    private readonly Counter<long> _observationsRecorded;

    private readonly Counter<long> _ruleHitsRecorded;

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
}
