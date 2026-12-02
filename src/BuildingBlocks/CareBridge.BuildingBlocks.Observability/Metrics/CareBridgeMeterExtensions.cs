using System.Diagnostics.Metrics;

namespace CareBridge.BuildingBlocks.Observability.Metrics;

/// <summary>
/// Creates CareBridge meters and instruments that follow <see cref="MetricConventions"/>. A name or unit that breaks the
/// conventions throws <see cref="ArgumentException"/> when the instrument is created.
/// </summary>
/// <example>
/// A context's metrics class, registered as a singleton:
/// <code>
/// public sealed class MonitoringMetrics
/// {
///     private static readonly MetricTagKey Severity = MetricTagKey.Create("carebridge.alert.severity");
///     private readonly Counter&lt;long&gt; _alertsRaised;
///
///     public MonitoringMetrics(IMeterFactory meterFactory)
///     {
///         var meter = meterFactory.CreateCareBridgeMeter("CareBridge.Monitoring");
///         _alertsRaised = meter.CreateCareBridgeCounter("carebridge.alerts.raised", "{alert}", "Alerts raised.");
///     }
///
///     public void AlertRaised(AlertSeverity severity) => _alertsRaised.Add(1, Severity.With(severity));
/// }
/// </code>
/// </example>
public static class CareBridgeMeterExtensions
{
    /// <summary>
    /// Creates (or returns the cached) meter named <paramref name="name"/> through the host's <see cref="IMeterFactory"/>,
    /// which disposes it with the service provider.
    /// </summary>
    /// <param name="meterFactory">The host's meter factory.</param>
    /// <param name="name">The meter name, <c>CareBridge.&lt;Area&gt;</c>.</param>
    /// <returns>The meter.</returns>
    public static Meter CreateCareBridgeMeter(this IMeterFactory meterFactory, string name)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        MetricConventions.EnsureValidMeterName(name, nameof(name));

        return meterFactory.Create(new MeterOptions(name));
    }

    /// <summary>Creates a monotonic counter of things that happened, such as alerts raised.</summary>
    /// <param name="meter">A CareBridge meter.</param>
    /// <param name="name">The instrument name, <c>carebridge.&lt;things&gt;.&lt;what happened&gt;</c>.</param>
    /// <param name="unit">The UCUM unit, usually a <c>{thing}</c> annotation.</param>
    /// <param name="description">What one increment means. Shown in the dashboard.</param>
    /// <returns>The counter.</returns>
    public static Counter<long> CreateCareBridgeCounter(this Meter meter, string name, string unit, string description)
    {
        ArgumentNullException.ThrowIfNull(meter);
        MetricConventions.EnsureValidMeterName(meter.Name, nameof(meter));
        MetricConventions.EnsureValidInstrumentName(name, nameof(name));
        MetricConventions.EnsureValidUnit(unit, nameof(unit));
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        return meter.CreateCounter<long>(name, unit, description);
    }
}
