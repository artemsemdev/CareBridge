using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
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

        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            // Retry, circuit breaker and timeouts with the Microsoft.Extensions.Http.Resilience defaults.
            http.AddStandardResilienceHandler();

            // Resolve logical names such as http://care-management through Aspire service discovery.
            http.AddServiceDiscovery();
        });

        return builder;
    }

    /// <summary>
    /// Configures OpenTelemetry logging, metrics and tracing. The OTLP exporter is enabled only when
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set (the Aspire AppHost sets it to the dashboard).
    /// </summary>
    public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(WolverineTelemetryName);
            })
            .WithTracing(tracing =>
            {
                tracing.AddSource(builder.Environment.ApplicationName)
                    .AddSource(WolverineTelemetryName)
                    .AddAspNetCoreInstrumentation(options =>
                        // Health probes run every few seconds; keep them out of the traces.
                        options.Filter = context => !context.Request.Path.StartsWithSegments(HealthEndpointPrefix))
                    .AddHttpClientInstrumentation();
            });

        builder.AddOpenTelemetryExporters();

        return builder;
    }

    private static TBuilder AddOpenTelemetryExporters<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        var useOtlpExporter = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

        if (useOtlpExporter)
        {
            builder.Services.AddOpenTelemetry().UseOtlpExporter();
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
    /// Maps <c>/health/live</c> (checks tagged <c>live</c>) and <c>/health/ready</c> (all checks).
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

        app.MapHealthChecks(ReadinessEndpointPath);

        app.MapHealthChecks(LivenessEndpointPath, new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(LiveTag),
        });

        return app;
    }
}
