using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability;
using CareBridge.BuildingBlocks.Observability.Metrics;
using CareBridge.Shared.Contracts.Enums;
using CareBridge.Shared.Infrastructure.Telemetry;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingBlocks.Observability.Tests.Legacy;

/// <summary>
/// The domain metrics of the v0.6 services: the names are a contract with dashboards and alerts, and the v2 contexts
/// keep them, so a rename must fail here first.
/// </summary>
public sealed class DomainMetricsTests : IDisposable
{
    private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().AddSingleton<DomainMetrics>().BuildServiceProvider();
    private readonly MeterListener _listener = new();
    private readonly List<Measurement> _measurements = [];

    public DomainMetricsTests()
    {
        // Resolved once: the listener sees instruments published by every test in the process, possibly after this
        // provider is disposed, so the callback must not touch the provider.
        var meterFactory = _services.GetRequiredService<IMeterFactory>();
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            // Only the meters this provider created, so tests running in parallel do not see each other's measurements.
            if (instrument.Meter.Name.StartsWith(CareBridgeTelemetry.NamePrefix + ".", StringComparison.Ordinal)
                && ReferenceEquals(instrument.Meter.Scope, meterFactory))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            lock (_measurements)
            {
                _measurements.Add(new Measurement(instrument.Meter.Name, instrument.Name, instrument.Unit, value, tags.ToArray()));
            }
        });
        _listener.Start();
    }

    private DomainMetrics Metrics => _services.GetRequiredService<DomainMetrics>();

    [Fact]
    public void CaseOpened_CountsOneCaseOnTheCareManagementMeter()
    {
        Metrics.CaseOpened();

        var measurement = _measurements.ShouldHaveSingleItem();
        measurement.Meter.ShouldBe("CareBridge.CareManagement");
        measurement.Instrument.ShouldBe("carebridge.cases.opened");
        measurement.Unit.ShouldBe("{case}");
        measurement.Value.ShouldBe(1);
        measurement.Tags.ShouldBeEmpty();
    }

    [Fact]
    public void ObservationIngested_CountsByObservationType()
    {
        Metrics.ObservationIngested(ObservationType.HeartRate);

        var measurement = _measurements.ShouldHaveSingleItem();
        measurement.Meter.ShouldBe("CareBridge.Monitoring");
        measurement.Instrument.ShouldBe("carebridge.observations.ingested");
        measurement.Unit.ShouldBe("{observation}");
        measurement.Tags.ShouldBe([new("carebridge.observation.type", "HeartRate")]);
    }

    [Fact]
    public void AlertRaised_CountsBySeverityAndType()
    {
        Metrics.AlertRaised(Severity.Critical, AlertType.AbnormalReading);

        var measurement = _measurements.ShouldHaveSingleItem();
        measurement.Meter.ShouldBe("CareBridge.Monitoring");
        measurement.Instrument.ShouldBe("carebridge.alerts.raised");
        measurement.Unit.ShouldBe("{alert}");
        measurement.Tags.ShouldBe(
            [new("carebridge.alert.severity", "Critical"), new("carebridge.alert.type", "AbnormalReading")],
            ignoreOrder: true);
    }

    [Fact]
    public void Names_FollowTheConventions()
    {
        MetricConventions.IsValidMeterName(DomainMetrics.CareManagementMeterName).ShouldBeTrue();
        MetricConventions.IsValidMeterName(DomainMetrics.MonitoringMeterName).ShouldBeTrue();
        MetricConventions.IsValidInstrumentName(DomainMetrics.CasesOpened).ShouldBeTrue();
        MetricConventions.IsValidInstrumentName(DomainMetrics.ObservationsIngested).ShouldBeTrue();
        MetricConventions.IsValidInstrumentName(DomainMetrics.AlertsRaised).ShouldBeTrue();
    }

    public void Dispose()
    {
        _listener.Dispose();
        _services.Dispose();
    }

    private sealed record Measurement(string Meter, string Instrument, string? Unit, long Value, KeyValuePair<string, object?>[] Tags);
}
