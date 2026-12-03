using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Tests.Infrastructure;

/// <summary>The observation metric: recorded observations, counted by source, never tagged with a reading.</summary>
public sealed class MonitoringMetricsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Recorded_CountsTheObservationsBySource()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var metrics = new MonitoringMetrics(services.GetRequiredService<IMeterFactory>());
        var recorded = new List<(string Instrument, long Value, IReadOnlyList<string> TagKeys, string? Source)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == MonitoringTelemetry.Name)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            var keys = new List<string>();
            string? source = null;
            foreach (var tag in tags)
            {
                keys.Add(tag.Key);
                if (tag.Key == "carebridge.observation.source")
                {
                    source = (string?)tag.Value;
                }
            }

            recorded.Add((instrument.Name, value, keys, source));
        });
        listener.Start();

        metrics.Recorded([Record(ObservationSource.Device), Record(ObservationSource.Manual), Record(ObservationSource.Device)]);

        recorded.Select(measurement => (measurement.Instrument, measurement.Value, measurement.Source)).ShouldBe(
            [
                (MonitoringMetrics.ObservationsRecorded, 2L, "Device"),
                (MonitoringMetrics.ObservationsRecorded, 1L, "Manual"),
            ],
            ignoreOrder: true);
        recorded.ShouldAllBe(measurement => measurement.TagKeys.Count == 1 && measurement.TagKeys[0] == "carebridge.observation.source");
    }

    private static Observation Record(ObservationSource source)
    {
        var measurement = Measurement.Create(ObservationType.HeartRate, 72m, "/min").Value.ShouldBeOfType<Measurement>();
        var effectiveAt = EffectiveTime.Create(Now.AddMinutes(-5), Now).Value.ShouldBeOfType<EffectiveTime>();
        return Observation.Record(Guid.CreateVersion7(), measurement, effectiveAt, source, Now).Value.ShouldBeOfType<Observation>();
    }
}
