using Azure.Monitor.OpenTelemetry.Exporter;
using CareBridge.BuildingBlocks.Observability;
using CareBridge.ServiceDefaults.Chaos;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

// The Aspire template puts these extensions in Microsoft.Extensions.Hosting so that every Program.cs can call
// builder.AddServiceDefaults() without an extra using directive. CareBridge keeps that convention.
namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Common Aspire service defaults for CareBridge v2 services: OpenTelemetry (logs, metrics, traces),
/// health checks, standard HttpClient resilience and service discovery.
/// Based on the Aspire 17 <c>aspire-servicedefaults</c> template. See https://aka.ms/aspire/service-defaults.
/// </summary>
public static class ServiceDefaultsExtensions
{
    /// <summary>Liveness probe path: only checks tagged <see cref="LiveTag"/> run.</summary>
    public const string LivenessEndpointPath = "/health/live";

    /// <summary>Readiness probe path: every registered health check must pass.</summary>
    public const string ReadinessEndpointPath = "/health/ready";

    /// <summary>Tag for health checks that decide whether the process is alive (and must not be restarted).</summary>
    public const string LiveTag = "live";

    private const string HealthEndpointPrefix = "/health";

    // Wolverine's ActivitySource and Meter (ADR-016 §5): traces continue across Service Bus hops.
    private const string WolverineTelemetryName = "Wolverine";

    // Set by the Aspire AppHost to the resource name; the OpenTelemetry SDK reads it for service.name.
    private const string ServiceNameVariable = "OTEL_SERVICE_NAME";

    private const string DeploymentEnvironmentAttribute = "deployment.environment.name";

    /// <summary>
    /// Set by the AppHost on every app when it is published to Azure (#96): the Application Insights connection string
    /// (<c>WithReference(appInsights)</c>). Never set locally, so <c>aspire run</c> and the tests export nothing to Azure.
    /// </summary>
    public const string ApplicationInsightsConnectionStringVariable = "APPLICATIONINSIGHTS_CONNECTION_STRING";

    /// <summary>
    /// Adds OpenTelemetry, default health checks, service discovery and the standard resilience handler
    /// for every <see cref="System.Net.Http.HttpClient"/> created through <c>IHttpClientFactory</c>.
    /// </summary>
    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ConfigureOpenTelemetry();

        builder.AddDefaultHealthChecks();

        builder.Services.AddServiceDiscovery();

        // Fault injection for the resilience tests (#92): only in Testing or Development and only when Chaos:Enabled is
        // true; anywhere else that setting stops the host here.
        var chaos = builder.AddCareBridgeChaos();

        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            // Retry, circuit breaker and timeouts with the Microsoft.Extensions.Http.Resilience defaults.
            http.AddStandardResilienceHandler();

            // Innermost, so the standard handler's retries and circuit breaker see the injected faults as real ones.
            if (chaos)
            {
                http.AddResilienceHandler("carebridge-chaos", (pipeline, context) =>
                    pipeline.AddCareBridgeChaos(context.ServiceProvider.GetRequiredService<IOptionsMonitor<CareBridgeChaosOptions>>()));
            }

            // Resolve logical names such as http://care-management through Aspire service discovery.
            http.AddServiceDiscovery();
        });

        return builder;
    }

    /// <summary>
    /// Registers <see cref="CareBridgeChaosOptions"/> and, when chaos is on (<see cref="CareBridgeChaos.IsActive"/>), a
    /// start-up warning. Called by <see cref="AddServiceDefaults{TBuilder}"/>.
    /// </summary>
    /// <param name="builder">The host builder.</param>
    /// <returns><see langword="true"/> when the chaos strategies are to be added to the host's HTTP clients.</returns>
    private static bool AddCareBridgeChaos<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        var active = CareBridgeChaos.IsActive(builder.Configuration, builder.Environment);
        builder.Services.AddOptions<CareBridgeChaosOptions>().BindConfiguration(CareBridgeChaosOptions.SectionName);
        if (active)
        {
            builder.Services.AddHostedService<ChaosStartupWarning>();
        }

        return active;
    }

    /// <summary>
    /// Configures OpenTelemetry logging, metrics and tracing (docs/developer/observability.md). The OTLP exporter is
    /// enabled only when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set (the Aspire AppHost sets it to the dashboard), and the
    /// Azure Monitor exporter only when <see cref="ApplicationInsightsConnectionStringVariable"/> is set (in Azure, #96).
    /// </summary>
    /// <remarks>
    /// Every <c>ActivitySource</c> and <c>Meter</c> named <c>CareBridge.*</c> is registered
    /// (<see cref="CareBridgeTelemetry"/>), so a context's own spans and domain metrics need no wiring here.
    /// </remarks>
    public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            // Scopes become log attributes.
            logging.IncludeScopes = true;
        });

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => ConfigureResource(resource, builder))
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(WolverineTelemetryName)
                    .AddMeter(CareBridgeTelemetry.MeterWildcard);
            })
            .WithTracing(tracing =>
            {
                tracing.AddSource(builder.Environment.ApplicationName)
                    .AddSource(WolverineTelemetryName)
                    .AddSource(CareBridgeTelemetry.ActivitySourceWildcard)
                    .AddAspNetCoreInstrumentation(options =>
                        // Health probes run every few seconds; keep them out of the traces.
                        options.Filter = context => !context.Request.Path.StartsWithSegments(HealthEndpointPrefix))
                    .AddHttpClientInstrumentation();
            });

        builder.AddOpenTelemetryExporters();

        return builder;
    }

    private static void ConfigureResource<TBuilder>(ResourceBuilder resource, TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        // Under Aspire, OTEL_SERVICE_NAME is the resource name, which the dashboard matches telemetry to, so it must win.
        // Without it (tests, a plain `dotnet run`), name the service after the application instead of unknown_service.
        if (string.IsNullOrWhiteSpace(builder.Configuration[ServiceNameVariable]))
        {
            resource.AddService(builder.Environment.ApplicationName);
        }

        resource.AddAttributes([new(DeploymentEnvironmentAttribute, builder.Environment.EnvironmentName)]);
    }

    private static TBuilder AddOpenTelemetryExporters<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        var useOtlpExporter = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

        if (useOtlpExporter)
        {
            builder.Services.AddOpenTelemetry().UseOtlpExporter();
        }

        // Azure (#96): the same logs, metrics and traces go to the environment's workspace-based Application Insights, where
        // the workbook and the SLO alerts read them (docs/architecture/observability.md). Spans become AppRequests and
        // AppDependencies rows, the CareBridge.* and Wolverine instruments AppMetrics rows named after the instrument.
        var applicationInsights = builder.Configuration[ApplicationInsightsConnectionStringVariable];
        if (!string.IsNullOrWhiteSpace(applicationInsights))
        {
            builder.Services.AddOpenTelemetry().UseAzureMonitorExporter(options => options.ConnectionString = applicationInsights);
        }

        return builder;
    }

    /// <summary>Adds a default liveness check so the process reports alive as soon as it is responsive.</summary>
    public static TBuilder AddDefaultHealthChecks<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), [LiveTag]);

        return builder;
    }

    /// <summary>
    /// Maps <c>/health/live</c> (checks tagged <c>live</c>) and <c>/health/ready</c> (all checks), both anonymous.
    /// </summary>
    /// <remarks>
    /// Unlike the Aspire template, the endpoints are mapped in every environment, because Azure Container Apps
    /// uses them as liveness and readiness probes (ADR-017). The default response writer returns only the
    /// aggregate status (<c>Healthy</c>, <c>Degraded</c> or <c>Unhealthy</c>), never check names, exceptions
    /// or connection details.
    /// </remarks>
    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The probes are the only anonymous endpoints of a service (ADR-018 §3): the AppHost and Azure Container Apps call
        // them without a token. Everything else falls under the security building block's deny-by-default policy.
        app.MapHealthChecks(ReadinessEndpointPath)
            .AllowAnonymous();

        app.MapHealthChecks(LivenessEndpointPath, new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(LiveTag),
        }).AllowAnonymous();

        return app;
    }
}
