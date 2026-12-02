using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;

namespace BuildingBlocks.Observability.Tests.Metrics;

/// <summary>
/// A v2 context's meter needs no wiring: <c>AddServiceDefaults()</c> exports every meter named <c>CareBridge.*</c>.
/// </summary>
[Collection(MetricExportTestGroup.Name)]
public sealed class ServiceDefaultsMetricExportTests
{
    private const string MeterName = "CareBridge.ObservabilityTests";
    private const string InstrumentName = "carebridge.samples.recorded";

    private enum SampleKind
    {
        Synthetic,
    }

    [Fact]
    public void AddServiceDefaults_ExportsACareBridgeMeter_WithoutRegisteringIt()
    {
        var exported = new List<MetricSnapshot>();
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            ApplicationName = "v2-metrics-test-service",
        });
        builder.AddServiceDefaults();
        builder.Services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddInMemoryExporter(exported));

        using var host = builder.Build();
        var meterProvider = host.Services.GetRequiredService<MeterProvider>();
        var meter = host.Services.GetRequiredService<IMeterFactory>().CreateCareBridgeMeter(MeterName);
        var counter = meter.CreateCareBridgeCounter(InstrumentName, "{sample}", "Samples recorded by the test.");
        var kind = MetricTagKey.Create("carebridge.sample.kind");

        counter.Add(2, kind.With(SampleKind.Synthetic));
        meterProvider.ForceFlush(timeoutMilliseconds: 10_000).ShouldBeTrue();

        var metric = ExportedMetrics.Latest(exported, InstrumentName);
        metric.MeterName.ShouldBe(MeterName);
        metric.Unit.ShouldBe("{sample}");
        var point = metric.MetricPoints.ShouldHaveSingleItem();
        point.GetSumLong().ShouldBe(2);
        ExportedMetrics.Tags(point).ShouldBe([new("carebridge.sample.kind", "Synthetic")]);
    }
}
