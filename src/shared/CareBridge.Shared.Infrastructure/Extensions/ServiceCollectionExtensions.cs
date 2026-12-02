using CareBridge.Shared.Contracts.Serialization;
using CareBridge.Shared.Infrastructure.Correlation;
using CareBridge.Shared.Infrastructure.HealthChecks;
using CareBridge.Shared.Infrastructure.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Trace;

namespace CareBridge.Shared.Infrastructure.Extensions;

public static class ServiceCollectionExtensions
{
    private static readonly string[] ProbePaths = ["/startup", "/ready", "/healthz"];

    public static WebApplicationBuilder AddCareBridgeDefaults(this WebApplicationBuilder builder)
    {
        // Telemetry (#42): ILogger, metrics and traces through OpenTelemetry, exported over OTLP to the Aspire
        // dashboard when OTEL_EXPORTER_OTLP_ENDPOINT is set. Only the telemetry part of ServiceDefaults: the legacy
        // services keep their own health checks and per-client resilience pipeline (AddCareBridgeResilience).
        // Log levels come from the "Logging" section of appsettings.json; service.name is the Aspire resource name
        // (OTEL_SERVICE_NAME) or the application name; the CorrelationId travels as a log scope.
        builder.ConfigureOpenTelemetry();
        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddSqlClientInstrumentation());
        builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
        {
            // ServiceDefaults drops /health/*; the legacy probes poll /startup, /ready and /healthz instead.
            var defaultFilter = options.Filter;
            options.Filter = context =>
                !ProbePaths.Any(path => context.Request.Path.StartsWithSegments(path))
                && (defaultFilter?.Invoke(context) ?? true);
        });

        builder.Services.AddSingleton<CorrelationIdAccessor>();
        builder.Services.AddSingleton<ICorrelationIdAccessor>(sp => sp.GetRequiredService<CorrelationIdAccessor>());
        builder.Services.AddSingleton<DomainMetrics>();
        builder.Services.AddSingleton<MessagingMetrics>();

        builder.Services.AddSingleton<StartupHealthCheck>();
        builder.Services.AddHealthChecks()
            .AddCheck<StartupHealthCheck>("startup", tags: ["startup"]);

        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonDefaults.Options.PropertyNamingPolicy;
            options.SerializerOptions.PropertyNameCaseInsensitive = JsonDefaults.Options.PropertyNameCaseInsensitive;
            foreach (var converter in JsonDefaults.Options.Converters)
            {
                options.SerializerOptions.Converters.Add(converter);
            }
        });

        return builder;
    }

    public static WebApplication UseCareBridgeDefaults(this WebApplication app)
    {
        // Request logging is gone with Serilog: the ASP.NET Core server spans and http.server.request.duration
        // metrics record method, route, status code and duration, and unhandled exceptions are logged below.
        app.UseMiddleware<Middleware.CorrelationIdMiddleware>();
        app.UseMiddleware<Middleware.ExceptionHandlerMiddleware>();

        var startupCheck = app.Services.GetRequiredService<StartupHealthCheck>();
        startupCheck.IsReady = true;

        return app;
    }

    public static IEndpointRouteBuilder MapCareBridgeHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/startup", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("startup")
        });

        endpoints.MapHealthChecks("/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready") || check.Tags.Contains("startup")
        });

        endpoints.MapHealthChecks("/healthz", new HealthCheckOptions
        {
            Predicate = _ => false // Liveness: just checks the process is running
        });

        return endpoints;
    }
}
