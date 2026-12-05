using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace BuildingBlocks.Observability.Tests.Metrics;

/// <summary>
/// The Azure Monitor exporter (#96): <c>AddServiceDefaults()</c> adds it only when the AppHost has set the Application
/// Insights connection string, which happens in Azure only, so <c>aspire run</c> and the tests never export to Azure.
/// Nothing here starts the host, so no telemetry is sent.
/// </summary>
public sealed class ServiceDefaultsAzureMonitorTests
{
    // Synthetic: an all-zero instrumentation key and an ingestion endpoint that cannot resolve.
    private const string ConnectionString =
        "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=https://ingestion.invalid/";

    [Fact]
    public void AddServiceDefaults_WithoutTheConnectionString_DoesNotAddTheAzureMonitorExporter()
    {
        var builder = CreateBuilder(connectionString: null);

        builder.AddServiceDefaults();

        builder.Services.ShouldNotContain(service => IsAzureMonitorService(service));
    }

    [Fact]
    public void AddServiceDefaults_WithTheConnectionString_ExportsToApplicationInsights()
    {
        var builder = CreateBuilder(ConnectionString);

        builder.AddServiceDefaults();

        builder.Services.ShouldContain(service => IsAzureMonitorService(service));
        using var services = builder.Services.BuildServiceProvider();
        services.GetRequiredService<IOptionsMonitor<AzureMonitorExporterOptions>>().Get(Options.DefaultName)
            .ConnectionString.ShouldBe(ConnectionString);
    }

    private static HostApplicationBuilder CreateBuilder(string? connectionString)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            ApplicationName = "v2-azure-monitor-test-service",
        });
        if (connectionString is not null)
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ServiceDefaultsExtensions.ApplicationInsightsConnectionStringVariable] = connectionString,
            });
        }

        return builder;
    }

    private static bool IsAzureMonitorService(ServiceDescriptor service) =>
        service.ServiceType.FullName?.Contains("AzureMonitor", StringComparison.Ordinal) == true
        || (service.ServiceType.IsGenericType
            && service.ServiceType.GenericTypeArguments.Any(argument => argument == typeof(AzureMonitorExporterOptions)));
}
