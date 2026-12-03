using System.Diagnostics;
using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;
using Monitoring.Domain.Observations;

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

    /// <summary>Gets the context's spans: one per use case that is worth its own span in a trace.</summary>
    public static ActivitySource ActivitySource { get; } = new(Name);
}

/// <summary>
/// The context's domain metrics on the <c>CareBridge.Monitoring</c> meter. Instruments follow the metric conventions
/// (<c>carebridge.&lt;things&gt;.&lt;what happened&gt;</c>, UCUM units, bounded tag values), which
/// <see cref="CareBridgeMeterExtensions"/> checks when the meter is created. Readings are never a tag.
/// </summary>
internal sealed class MonitoringMetrics
{
    /// <summary>The counter of recorded observations, tagged with their source (manual entry or device feed).</summary>
    public const string ObservationsRecorded = "carebridge.observations.recorded";

    private static readonly MetricTagKey SourceTag = MetricTagKey.Create("carebridge.observation.source");

    private readonly Counter<long> _observationsRecorded;

    public MonitoringMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.CreateCareBridgeMeter(MonitoringTelemetry.Name);
        _observationsRecorded = meter.CreateCareBridgeCounter(
            ObservationsRecorded,
            "{observation}",
            "Observations recorded, by source: manual entry or a device feed.");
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
}
