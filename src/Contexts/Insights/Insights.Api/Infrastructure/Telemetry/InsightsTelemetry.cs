using System.Diagnostics;
using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;
using Insights.Domain.Projections;

namespace Insights.Api.Infrastructure.Telemetry;

/// <summary>
/// The context's telemetry names. The <see cref="ActivitySource"/> and the meter are both named
/// <c>CareBridge.Insights</c>, so ServiceDefaults exports them through its <c>CareBridge.*</c> wildcards without any
/// registration (docs/developer/observability.md).
/// </summary>
internal static class InsightsTelemetry
{
    /// <summary>The name of the context's <see cref="ActivitySource"/> and meter.</summary>
    public const string Name = "CareBridge.Insights";

    /// <summary>The span attribute that carries the projected event's id. Ids are allowed in spans, never in metric tags.</summary>
    public const string EventIdAttribute = "carebridge.event.id";

    /// <summary>The span attribute that carries the projected event's type.</summary>
    public const string EventTypeAttribute = "carebridge.event.type";

    /// <summary>The span attribute that tells whether the event was a duplicate.</summary>
    public const string DuplicateAttribute = "carebridge.event.duplicate";

    /// <summary>Gets the context's spans: one per projected event and one per rebuild.</summary>
    public static ActivitySource ActivitySource { get; } = new(Name);
}

/// <summary>
/// The context's metrics on the <c>CareBridge.Insights</c> meter. Instruments follow the metric conventions
/// (<c>carebridge.&lt;things&gt;.&lt;what happened&gt;</c>, UCUM units, bounded tag values), which
/// <see cref="CareBridgeMeterExtensions"/> checks when the meter is created.
/// </summary>
/// <remarks>Public because the event projector, which a public Wolverine handler takes, records them.</remarks>
public sealed class InsightsMetrics
{
    /// <summary>The counter of events projected for the first time.</summary>
    public const string EventsProjected = "carebridge.events.projected";

    /// <summary>The counter of events archived already, and so skipped.</summary>
    public const string EventsSkipped = "carebridge.events.skipped";

    private static readonly MetricTagKey CategoryTag = MetricTagKey.Create("carebridge.event.category");

    private readonly Counter<long> _projected;

    private readonly Counter<long> _skipped;

    /// <summary>Initializes a new instance of the <see cref="InsightsMetrics"/> class.</summary>
    /// <param name="meterFactory">The meter factory.</param>
    public InsightsMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.CreateCareBridgeMeter(InsightsTelemetry.Name);
        _projected = meter.CreateCareBridgeCounter(EventsProjected, "{event}", "Integration events archived and projected, by timeline category.");
        _skipped = meter.CreateCareBridgeCounter(EventsSkipped, "{event}", "Integration events skipped because an event with the same id was archived already.");
    }

    /// <summary>Records an event projected for the first time, after its transaction committed.</summary>
    /// <param name="category">The event's timeline category.</param>
    public void Projected(TimelineCategory category) => _projected.Add(1, CategoryTag.With(category));

    /// <summary>Records a duplicate event.</summary>
    /// <param name="category">The event's timeline category.</param>
    public void Skipped(TimelineCategory category) => _skipped.Add(1, CategoryTag.With(category));
}
