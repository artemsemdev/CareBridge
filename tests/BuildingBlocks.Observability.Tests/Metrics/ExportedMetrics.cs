using OpenTelemetry.Metrics;

namespace BuildingBlocks.Observability.Tests.Metrics;

/// <summary>Reads what an <c>InMemoryExporter</c> metric reader exported.</summary>
internal static class ExportedMetrics
{
    /// <summary>
    /// Returns the latest export of the instrument <paramref name="name"/>. Snapshots are cumulative, so the latest one
    /// holds every measurement recorded so far.
    /// </summary>
    public static MetricSnapshot Latest(IEnumerable<MetricSnapshot> exported, string name) =>
        exported.LastOrDefault(metric => metric.Name == name)
        ?? throw new ShouldAssertException($"No metric named '{name}' was exported. Exported: {string.Join(", ", exported.Select(m => m.Name).Distinct())}");

    /// <summary>Returns the tags of a metric point, ordered by key.</summary>
    public static KeyValuePair<string, object?>[] Tags(MetricPoint point)
    {
        var tags = new List<KeyValuePair<string, object?>>();
        foreach (var tag in point.Tags)
        {
            tags.Add(tag);
        }

        return [.. tags.OrderBy(tag => tag.Key, StringComparer.Ordinal)];
    }
}
