using System.Diagnostics;
using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;

namespace SampleContext.Api.Infrastructure.Telemetry;

/// <summary>
/// The context's telemetry names. The <see cref="ActivitySource"/> and the meter are both named
/// <c>CareBridge.SampleContext</c>, so ServiceDefaults exports them through its <c>CareBridge.*</c> wildcards without any
/// registration (docs/developer/observability.md).
/// </summary>
internal static class SampleContextTelemetry
{
    /// <summary>The name of the context's <see cref="ActivitySource"/> and meter.</summary>
    public const string Name = "CareBridge.SampleContext";

    /// <summary>The span attribute that carries the example item's id. Ids are allowed in spans, never in metric tags.</summary>
    public const string ExampleItemIdAttribute = "carebridge.example_item.id";

    /// <summary>Gets the context's spans: one per use case that is worth its own span in a trace.</summary>
    public static ActivitySource ActivitySource { get; } = new(Name);
}

/// <summary>
/// The context's domain metrics on the <c>CareBridge.SampleContext</c> meter. Instruments follow the metric conventions
/// (<c>carebridge.&lt;things&gt;.&lt;what happened&gt;</c>, UCUM units, bounded tag values), which
/// <see cref="CareBridgeMeterExtensions"/> checks when the meter is created.
/// </summary>
internal sealed class SampleContextMetrics
{
    /// <summary>The counter of opened example items.</summary>
    public const string ExampleItemsOpened = "carebridge.example_items.opened";

    private readonly Counter<long> _exampleItemsOpened;

    public SampleContextMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.CreateCareBridgeMeter(SampleContextTelemetry.Name);
        _exampleItemsOpened = meter.CreateCareBridgeCounter(ExampleItemsOpened, "{example_item}", "Example items opened.");
    }

    /// <summary>Records an opened example item, after its transaction committed.</summary>
    public void ExampleItemOpened() => _exampleItemsOpened.Add(1);
}
