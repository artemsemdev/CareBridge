using System.Reflection;
using CareBridge.BuildingBlocks.Data.Auditing;
using CareBridge.BuildingBlocks.Messaging;
using Insights.Api.Features.ProjectEvents;
using Insights.Api.Infrastructure.Persistence;
using Insights.Api.Infrastructure.Security;
using Insights.Api.Infrastructure.Telemetry;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wolverine;
using Cm = CareManagement.Contracts;
using Co = Coordination.Contracts;
using Mo = Monitoring.Contracts;
using No = Notifications.Contracts;

namespace Insights.Api.Infrastructure;

/// <summary>Registers the context's infrastructure: persistence, messaging, telemetry and the audit actor.</summary>
internal static class InfrastructureHostingExtensions
{
    /// <summary>
    /// The context name in kebab case: the Wolverine service name and the context's Service Bus subscription name. The
    /// AppHost uses the same name in <c>AddCareBridgeContext</c>, which makes <c>insights-db</c> the connection
    /// name of the database (<see cref="InsightsDbContext.ConnectionName"/>).
    /// </summary>
    public const string ContextName = Contracts.InsightsSubscription.Name;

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
                [$"ConnectionStrings:{InsightsDbContext.ConnectionName}"] = "Host=localhost;Database=openapi",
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
        // durable inbox in the context's database (docs/developer/messaging.md). Insights publishes nothing and consumes
        // every event of the other four contexts (InsightsEventsHandler; the subscriptions are declared in the AppHost and
        // listed in Infrastructure/Projections/ConsumedEvents.cs).
        builder.AddCareBridgeMessaging<InsightsDbContext>(ContextName, InsightsDbContext.ConnectionName, messaging => messaging
            .Subscribe<Cm.CaseOpened>()
            .Subscribe<Cm.CaseStatusChanged>()
            .Subscribe<Cm.CarePlanActivated>()
            .Subscribe<Cm.MilestoneCompleted>()
            .Subscribe<Cm.MilestoneSkipped>()
            .Subscribe<Cm.MilestoneMissed>()
            .Subscribe<Mo.ObservationRecorded>()
            .Subscribe<Mo.AlertRaised>()
            .Subscribe<Mo.AlertAcknowledged>()
            .Subscribe<Mo.AlertResolved>()
            .Subscribe<Mo.AlertEscalated>()
            .Subscribe<Co.TaskCreated>()
            .Subscribe<Co.TaskAssigned>()
            .Subscribe<Co.TaskStatusChanged>()
            .Subscribe<Co.TaskCompleted>()
            .Subscribe<Co.AppointmentBooked>()
            .Subscribe<Co.AppointmentStatusChanged>()
            .Subscribe<Co.AppointmentCompleted>()
            .Subscribe<Co.AppointmentMissed>()
            .Subscribe<No.NotificationSent>());

        if (buildTimeOpenApi)
        {
            // ...and Wolverine must not open the placeholders when the generator starts the host.
            builder.Services.DisableAllWolverineMessagePersistence();
            builder.Services.DisableAllExternalWolverineTransports();
        }

        // Timestamps at PostgreSQL's precision (microseconds): the archive's archived_at and the asOf of every answer.
        builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new DatabasePrecisionTimeProvider(TimeProvider.System)));

        // Archives and projects each consumed event (Features/ProjectEvents).
        builder.Services.AddScoped<EventProjector>();

        // The CareBridge.Insights meter. ServiceDefaults exports every CareBridge.* meter and ActivitySource.
        builder.Services.AddSingleton<InsightsMetrics>();

        // The created_by and updated_by audit columns record the subject (sub) of the validated token, never a value from
        // the request (ADR-018 §3).
        builder.Services.AddScoped<IAuditActorAccessor, CurrentActorAuditAccessor>();

        return builder;
    }

    private static bool IsBuildTimeOpenApiGeneration =>
        Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
}
