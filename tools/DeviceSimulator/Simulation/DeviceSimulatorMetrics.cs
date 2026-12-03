using System.Diagnostics.Metrics;
using CareBridge.DeviceSimulator.Monitoring;

namespace CareBridge.DeviceSimulator.Simulation;

/// <summary>
/// The simulator's metrics on the <c>CareBridge.DeviceSimulator</c> meter, which ServiceDefaults exports with every
/// <c>CareBridge.*</c> meter: readings and batches by outcome. Readings are never a tag.
/// </summary>
internal sealed class DeviceSimulatorMetrics
{
    /// <summary>The meter name.</summary>
    public const string MeterName = "CareBridge.DeviceSimulator";

    private readonly Counter<long> _readings;
    private readonly Counter<long> _batches;

    /// <summary>Initializes a new instance of the <see cref="DeviceSimulatorMetrics"/> class.</summary>
    /// <param name="meterFactory">The meter factory.</param>
    public DeviceSimulatorMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        var meter = meterFactory.Create(MeterName);
        _readings = meter.CreateCounter<long>("carebridge.simulator.readings", "{reading}", "Readings sent to the monitoring batch API, by outcome.");
        _batches = meter.CreateCounter<long>("carebridge.simulator.batches", "{batch}", "Batch requests to the monitoring API, by outcome.");
    }

    /// <summary>Counts a sent batch and its readings.</summary>
    /// <param name="readings">The readings in the batch.</param>
    /// <param name="outcome">What became of it.</param>
    public void Sent(int readings, BatchOutcome outcome)
    {
        var tag = new KeyValuePair<string, object?>("carebridge.simulator.outcome", outcome.ToString());
        _batches.Add(1, tag);
        _readings.Add(readings, tag);
    }

    /// <summary>Counts readings dropped because too many waited.</summary>
    /// <param name="readings">The readings dropped.</param>
    public void Dropped(int readings) =>
        _readings.Add(readings, new KeyValuePair<string, object?>("carebridge.simulator.outcome", "Dropped"));
}
