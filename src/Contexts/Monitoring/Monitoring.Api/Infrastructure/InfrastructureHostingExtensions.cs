using System.Reflection;
using CareBridge.BuildingBlocks.Data.Auditing;
using CareBridge.BuildingBlocks.Messaging;
using CareManagement.Contracts;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Monitoring.Api.Features.EscalateAlerts;
using Monitoring.Api.Features.EvaluateRules;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Api.Infrastructure.Security;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Contracts;
using Wolverine;

namespace Monitoring.Api.Infrastructure;

/// <summary>Registers the context's infrastructure: persistence, messaging, telemetry and the audit actor.</summary>
internal static class InfrastructureHostingExtensions
{
    /// <summary>
    /// The context name in kebab case: the Wolverine service name and the context's Service Bus subscription name. The
    /// AppHost uses the same name in <c>AddCareBridgeContext</c>, which makes <c>monitoring-db</c> the connection
    /// name of the database (<see cref="MonitoringDbContext.ConnectionName"/>).
    /// </summary>
    public const string ContextName = "monitoring";

    public static IHostApplicationBuilder AddInfrastructure(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var buildTimeOpenApi = IsBuildTimeOpenApiGeneration;
        if (buildTimeOpenApi)
        {
            // The build-time OpenAPI generator (Microsoft.Extensions.ApiDescription.Server) runs Program.cs, and starts
            // the host, without the AppHost: no connection strings, no identity provider, no database, no broker.
            // Placeholders that carry no credentials keep every registration, and so the generated document, the same as
            // in a real run. The host's
            // logs (Wolverine starting up, the dead-letter monitor without a message store) would only clutter the build.
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{MonitoringDbContext.ConnectionName}"] = "Host=localhost;Database=openapi",
                ["ConnectionStrings:messaging"] = "Endpoint=sb://localhost;SharedAccessKeyName=openapi;SharedAccessKey=openapi;UseDevelopmentEmulator=true",
                // The security building block refuses to start without its trust settings; the generator sends no request.
                ["CareBridge:Security:Authority"] = "https://identity.invalid/realms/openapi",
                ["CareBridge:Security:Audience"] = "openapi",
                ["CareBridge:Security:AuthorizedParty"] = "openapi",
                ["Logging:LogLevel:Default"] = "None",
                ["Logging:LogLevel:Microsoft.AspNetCore"] = "None",
            });
        }

        // The DbContext (through AddCareBridgeDbContext), Wolverine over Service Bus, the transactional outbox and
        // durable inbox in the context's database, and IIntegrationEventPublisher / IUnitOfWork for the handlers
        // (docs/developer/messaging.md). The context publishes observation-recorded and the four alert events (#72), and
        // consumes care-management's milestone-missed from its "monitoring" subscription, which the AppHost declares
        // (#71, Features/RaiseMissedMilestoneAlerts). Rule evaluation (#70) runs on a durable local queue that ingestion
        // feeds through the same outbox (RuleEvaluationQueue), and the escalation of Critical alerts on another, as
        // scheduled messages (AlertEscalationQueue): no broker involved.
        builder.AddCareBridgeMessaging<MonitoringDbContext>(ContextName, MonitoringDbContext.ConnectionName, messaging => messaging
            .Publish<ObservationRecorded>()
            .Publish<AlertRaised>()
            .Publish<AlertAcknowledged>()
            .Publish<AlertResolved>()
            .Publish<AlertEscalated>()
            .Subscribe<MilestoneMissed>()
            .ConfigureWolverine(RuleEvaluationQueue.Configure)
            .ConfigureWolverine(AlertEscalationQueue.Configure));

        if (buildTimeOpenApi)
        {
            // ...and Wolverine must not open the placeholders when the generator starts the host.
            builder.Services.DisableAllWolverineMessagePersistence();
            builder.Services.DisableAllExternalWolverineTransports();
        }

        // Timestamps the domain records have PostgreSQL's microsecond precision, so a command's response and the next
        // read of the same row agree (DatabasePrecisionTimeProvider). Tests that need their own clock replace it.
        builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new DatabasePrecisionTimeProvider(TimeProvider.System)));

        // The CareBridge.Monitoring meter. ServiceDefaults exports every CareBridge.* meter and ActivitySource.
        builder.Services.AddSingleton<MonitoringMetrics>();

        // The created_by and updated_by audit columns record the subject (sub) of the validated token, never a value from
        // the request (ADR-018 §3).
        builder.Services.AddScoped<IAuditActorAccessor, CurrentActorAuditAccessor>();

        return builder;
    }

    private static bool IsBuildTimeOpenApiGeneration =>
        Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
}
