using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;

namespace Monitoring.Api.Tests.Infrastructure;

/// <summary>
/// The context's metrics: recorded observations counted by source, rule hits by kind and severity; never tagged with a
/// reading.
/// </summary>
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

    [Fact]
    public void HitsRecorded_CountsTheHitsByKindOfRuleAndSeverity()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var metrics = new MonitoringMetrics(services.GetRequiredService<IMeterFactory>());
        var recorded = new List<(long Value, Dictionary<string, object?> Tags)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Name == MonitoringMetrics.RuleHitsRecorded)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            var byKey = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var tag in tags)
            {
                byKey[tag.Key] = tag.Value;
            }

            recorded.Add((value, byKey));
        });
        listener.Start();
        var hits = RuleCatalog.LoadEmbedded().Evaluate(
            [
                Record(ObservationSource.Device, ObservationType.HeartRate, 130m),
                Record(ObservationSource.Device, ObservationType.HeartRate, 45m),
                Record(ObservationSource.Device, ObservationType.SystolicBloodPressure, 185m),
            ],
            [],
            Now);

        metrics.HitsRecorded(hits);

        recorded.Select(measurement => (measurement.Value, measurement.Tags["carebridge.rule.kind"], measurement.Tags["carebridge.rule_hit.severity"]))
            .ShouldBe([(2L, (object?)"Threshold", (object?)"High"), (1L, "Threshold", "Critical")], ignoreOrder: true);
        recorded.ShouldAllBe(measurement => measurement.Tags.Count == 2, "a hit is never tagged with a case, an observation or a reading");
    }

    [Fact]
    public void AlertMetrics_CountByTypeSeverityActionAndOutcome_NeverByAlertOrCase()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var metrics = new MonitoringMetrics(services.GetRequiredService<IMeterFactory>());
        var recorded = new List<(string Instrument, long Value, Dictionary<string, object?> Tags)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Name is MonitoringMetrics.AlertsRaised or MonitoringMetrics.AlertsTransitioned or MonitoringMetrics.RuleHitsDeduplicated)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            var byKey = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var tag in tags)
            {
                byKey[tag.Key] = tag.Value;
            }

            recorded.Add((instrument.Name, value, byKey));
        });
        listener.Start();
        var hits = RuleCatalog.LoadEmbedded().Evaluate(
            [
                Record(ObservationSource.Device, ObservationType.HeartRate, 130m),
                Record(ObservationSource.Device, ObservationType.HeartRate, 45m),
                Record(ObservationSource.Device, ObservationType.SystolicBloodPressure, 185m),
            ],
            [],
            Now);

        metrics.Raised([.. hits.Select(Alert.Raise)]);
        metrics.Transitioned(AlertAction.Acknowledge);
        metrics.Transitioned(AlertAction.Escalate);
        metrics.HitsDeduplicated(DeduplicationOutcome.Repeat, 3);
        metrics.HitsDeduplicated(DeduplicationOutcome.Duplicate, 0);

        recorded.Select(measurement => (measurement.Instrument, measurement.Value, string.Join(',', measurement.Tags.Values))).ShouldBe(
            [
                (MonitoringMetrics.AlertsRaised, 2L, "Threshold,High"),
                (MonitoringMetrics.AlertsRaised, 1L, "Threshold,Critical"),
                (MonitoringMetrics.AlertsTransitioned, 1L, "Acknowledge"),
                (MonitoringMetrics.AlertsTransitioned, 1L, "Escalate"),
                (MonitoringMetrics.RuleHitsDeduplicated, 3L, "Repeat"),
            ],
            ignoreOrder: true);
        recorded.SelectMany(measurement => measurement.Tags.Keys).Distinct().ShouldBe(
            ["carebridge.alert.type", "carebridge.alert.severity", "carebridge.alert.action", "carebridge.deduplication.outcome"],
            ignoreOrder: true);
    }

    private static Observation Record(ObservationSource source) => Record(source, ObservationType.HeartRate, 72m);

    private static Observation Record(ObservationSource source, ObservationType type, decimal value)
    {
        var measurement = Measurement.Create(type, value, type.Unit).Value.ShouldBeOfType<Measurement>();
        var effectiveAt = EffectiveTime.Create(Now.AddMinutes(-5), Now).Value.ShouldBeOfType<EffectiveTime>();
        return Observation.Record(Guid.CreateVersion7(), measurement, effectiveAt, source, Now).Value.ShouldBeOfType<Observation>();
    }
}
