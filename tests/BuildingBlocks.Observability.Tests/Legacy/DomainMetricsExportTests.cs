using BuildingBlocks.Observability.Tests.Metrics;
using CareBridge.Shared.Contracts.Enums;
using CareBridge.Shared.Infrastructure.Extensions;
using CareBridge.Shared.Infrastructure.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;

namespace BuildingBlocks.Observability.Tests.Legacy;

/// <summary>
/// The legacy domain metrics leave the process: a host built the way every v0.6 service builds itself
/// (<c>AddCareBridgeDefaults()</c>, which calls ServiceDefaults' <c>ConfigureOpenTelemetry()</c>) exports what
/// <see cref="DomainMetrics"/> records. This proves the <c>AddMeter("CareBridge.*")</c> registration in the real
/// pipeline; the OTLP exporter the Aspire dashboard receives from reads the same <c>MeterProvider</c>.
/// </summary>
[Collection(MetricExportTestGroup.Name)]
public sealed class DomainMetricsExportTests
{
    [Fact]
    public async Task LegacyServicePipeline_ExportsTheDomainMetrics_WithUnitsAndTags()
    {
        var exported = new List<MetricSnapshot>();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = "legacy-metrics-test-service",
            EnvironmentName = "Testing",
        });

        // No OTLP exporter, even when the tests run inside an Aspire session that sets the variable.
        builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"] = string.Empty;
        builder.AddCareBridgeDefaults();
        builder.Services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddInMemoryExporter(exported));

        await using var app = builder.Build();
        var meterProvider = app.Services.GetRequiredService<MeterProvider>();
        var domainMetrics = app.Services.GetRequiredService<DomainMetrics>();

        domainMetrics.CaseOpened();
        domainMetrics.AlertRaised(Severity.Critical, AlertType.AbnormalReading);
        meterProvider.ForceFlush(timeoutMilliseconds: 10_000).ShouldBeTrue();

        var casesOpened = ExportedMetrics.Latest(exported, DomainMetrics.CasesOpened);
        casesOpened.MeterName.ShouldBe(DomainMetrics.CareManagementMeterName);
        casesOpened.Unit.ShouldBe("{case}");
        casesOpened.MetricType.ShouldBe(MetricType.LongSum);
        var caseCount = casesOpened.MetricPoints.ShouldHaveSingleItem();
        caseCount.GetSumLong().ShouldBe(1);
        ExportedMetrics.Tags(caseCount).ShouldBeEmpty();

        var alertsRaised = ExportedMetrics.Latest(exported, DomainMetrics.AlertsRaised);
        alertsRaised.MeterName.ShouldBe(DomainMetrics.MonitoringMeterName);
        alertsRaised.Unit.ShouldBe("{alert}");
        var alertCount = alertsRaised.MetricPoints.ShouldHaveSingleItem();
        alertCount.GetSumLong().ShouldBe(1);
        ExportedMetrics.Tags(alertCount).ShouldBe(
        [
            new("carebridge.alert.severity", "Critical"),
            new("carebridge.alert.type", "AbnormalReading"),
        ]);
    }
}
