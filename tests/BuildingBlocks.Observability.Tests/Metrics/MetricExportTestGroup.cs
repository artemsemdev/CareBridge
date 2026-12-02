namespace BuildingBlocks.Observability.Tests.Metrics;

/// <summary>
/// Tests that export metrics through a real OpenTelemetry <c>MeterProvider</c>. A provider listens to every meter named
/// <c>CareBridge.*</c> in the process, not only to its own host's, so these tests run on their own, after the parallel
/// ones: a measurement another test records at the same time would otherwise be counted here too.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MetricExportTestGroup
{
    /// <summary>The collection name.</summary>
    public const string Name = "Metric export";
}
