using System.Diagnostics.Metrics;

namespace CareBridge.Bff.AccessAudit;

/// <summary>
/// The access audit's counter (#85), <c>carebridge.bff.access_audit.events</c> on the meter <see cref="MeterName"/>, by
/// outcome: <c>published</c> (Service Bus accepted it), <c>aggregated</c> (a read inside an open window, not audited
/// again), <c>dropped</c> (the queue was full or auditing is off) and <c>failed</c> (a send failed; it is retried).
/// Dropped and failed events are what an alert on the audit trail's completeness watches.
/// </summary>
/// <param name="meterFactory">The meter factory.</param>
internal sealed class AccessAuditMetrics(IMeterFactory meterFactory)
{
    /// <summary>The meter.</summary>
    public const string MeterName = "CareBridge.Bff.AccessAudit";

    /// <summary>The outcome attribute.</summary>
    public const string OutcomeAttribute = "carebridge.access_audit.outcome";

    private readonly Counter<long> _events = meterFactory.Create(MeterName).CreateCounter<long>(
        "carebridge.bff.access_audit.events",
        unit: "{event}",
        description: "Access events of case-scoped reads, by outcome: published, aggregated, dropped or failed.");

    /// <summary>Counts events Service Bus accepted.</summary>
    /// <param name="count">The number of events.</param>
    public void Published(int count) => Add(count, "published");

    /// <summary>Counts a read inside an open window.</summary>
    public void Aggregated() => Add(1, "aggregated");

    /// <summary>Counts an event that was not queued.</summary>
    public void Dropped() => Add(1, "dropped");

    /// <summary>Counts events whose send failed.</summary>
    /// <param name="count">The number of events.</param>
    public void Failed(int count) => Add(count, "failed");

    private void Add(int count, string outcome) =>
        _events.Add(count, new KeyValuePair<string, object?>(OutcomeAttribute, outcome));
}
