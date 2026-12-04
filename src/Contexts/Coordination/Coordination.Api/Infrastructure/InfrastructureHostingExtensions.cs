using System.Reflection;
using CareBridge.BuildingBlocks.Data.Auditing;
using CareBridge.BuildingBlocks.Messaging;
using Coordination.Api.Features.DetectMissedAppointments;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Api.Infrastructure.Security;
using Coordination.Api.Infrastructure.Telemetry;
using Coordination.Contracts;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Monitoring.Contracts;
using Wolverine;

namespace Coordination.Api.Infrastructure;

/// <summary>Registers the context's infrastructure: persistence, messaging, telemetry and the audit actor.</summary>
internal static class InfrastructureHostingExtensions
{
    /// <summary>
    /// The context name in kebab case: the Wolverine service name and the context's Service Bus subscription name. The
    /// AppHost uses the same name in <c>AddCareBridgeContext</c>, which makes <c>coordination-db</c> the connection
    /// name of the database (<see cref="CoordinationDbContext.ConnectionName"/>).
    /// </summary>
    public const string ContextName = "coordination";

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
                [$"ConnectionStrings:{CoordinationDbContext.ConnectionName}"] = "Host=localhost;Database=openapi",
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
        // (docs/developer/messaging.md). The context publishes the four task events (#77) and the four appointment events
        // (#78), and consumes monitoring's alert-raised from its "coordination" subscription, which the AppHost declares
        // (Features/CreateAlertTasks). The missed-appointment checks run on a durable local queue as scheduled messages
        // (MissedAppointmentQueue): no broker involved.
        builder.AddCareBridgeMessaging<CoordinationDbContext>(ContextName, CoordinationDbContext.ConnectionName, messaging => messaging
            .Publish<TaskCreated>()
            .Publish<TaskAssigned>()
            .Publish<TaskStatusChanged>()
            .Publish<TaskCompleted>()
            .Publish<AppointmentBooked>()
            .Publish<AppointmentStatusChanged>()
            .Publish<AppointmentCompleted>()
            .Publish<AppointmentMissed>()
            .Subscribe<AlertRaised>()
            .ConfigureWolverine(MissedAppointmentQueue.Configure));

        if (buildTimeOpenApi)
        {
            // ...and Wolverine must not open the placeholders when the generator starts the host.
            builder.Services.DisableAllWolverineMessagePersistence();
            builder.Services.DisableAllExternalWolverineTransports();
        }

        // Timestamps the domain records have PostgreSQL's microsecond precision, so a command's response and the next
        // read of the same row agree (DatabasePrecisionTimeProvider). Tests that need their own clock replace it.
        builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new DatabasePrecisionTimeProvider(TimeProvider.System)));

        // The CareBridge.Coordination meter. ServiceDefaults exports every CareBridge.* meter and ActivitySource.
        builder.Services.AddSingleton<CoordinationMetrics>();

        // The created_by and updated_by audit columns record the subject (sub) of the validated token, never a value from
        // the request (ADR-018 §3).
        builder.Services.AddScoped<IAuditActorAccessor, CurrentActorAuditAccessor>();

        return builder;
    }

    private static bool IsBuildTimeOpenApiGeneration =>
        Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
}
