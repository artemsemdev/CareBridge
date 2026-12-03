using System.Reflection;
using CareBridge.BuildingBlocks.Data.Auditing;
using CareBridge.BuildingBlocks.Messaging;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Api.Infrastructure.Security;
using CareManagement.Api.Infrastructure.Telemetry;
using CareManagement.Contracts;
using CareManagement.Domain.Templates;
using Coordination.Contracts;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wolverine;

namespace CareManagement.Api.Infrastructure;

/// <summary>
/// Registers the context's infrastructure: persistence, messaging, telemetry, the audit actor and the care-plan template
/// catalog.
/// </summary>
internal static class InfrastructureHostingExtensions
{
    /// <summary>
    /// The context name in kebab case: the Wolverine service name and the context's Service Bus subscription name. The
    /// AppHost uses the same name in <c>AddCareBridgeContext</c>, which makes <c>care-management-db</c> the connection
    /// name of the database (<see cref="CareManagementDbContext.ConnectionName"/>).
    /// </summary>
    public const string ContextName = "care-management";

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
                [$"ConnectionStrings:{CareManagementDbContext.ConnectionName}"] = "Host=localhost;Database=openapi",
                ["ConnectionStrings:messaging"] = "Endpoint=sb://localhost;SharedAccessKeyName=openapi;SharedAccessKey=openapi;UseDevelopmentEmulator=true",
                // The security building block refuses to start without its trust settings; the generator sends no request.
                ["CareBridge:Security:Authority"] = "https://identity.invalid/realms/openapi",
                ["CareBridge:Security:Audience"] = "openapi",
                ["CareBridge:Security:AuthorizedParty"] = "openapi",
                // No milestone scheduler run against the placeholder database while the generator holds the host.
                ["CareManagement:MilestoneScheduler:Enabled"] = "false",
                ["Logging:LogLevel:Default"] = "None",
                ["Logging:LogLevel:Microsoft.AspNetCore"] = "None",
            });
        }

        // The DbContext (through AddCareBridgeDbContext), Wolverine over Service Bus, the transactional outbox and
        // durable inbox in the context's database, and IIntegrationEventPublisher / IUnitOfWork for the handlers
        // (docs/developer/messaging.md). Every published event goes to its own topic and every consumed one comes from
        // this context's subscription on the producer's topic; the AppHost declares both (AddCareBridgeIntegrationEvent).
        // The endpoints and the scheduler map domain events to integration events (Features/Shared/IntegrationEventMapper)
        // and stage them in the same transaction as the aggregates; the Wolverine handlers in
        // Features/CompleteMilestoneFromCoordination cascade theirs through the same outbox.
        builder.AddCareBridgeMessaging<CareManagementDbContext>(ContextName, CareManagementDbContext.ConnectionName, messaging => messaging
            .Publish<CaseOpened>()
            .Publish<CaseStatusChanged>()
            .Publish<CarePlanActivated>()
            .Publish<MilestoneCompleted>()
            .Publish<MilestoneSkipped>()
            .Publish<MilestoneMissed>()
            .Subscribe<TaskCompleted>()
            .Subscribe<AppointmentCompleted>());

        if (buildTimeOpenApi)
        {
            // ...and Wolverine must not open the placeholders when the generator starts the host.
            builder.Services.DisableAllWolverineMessagePersistence();
            builder.Services.DisableAllExternalWolverineTransports();
        }

        // Timestamps the domain records have PostgreSQL's microsecond precision, so a command's response and the next
        // read of the same row agree (DatabasePrecisionTimeProvider). Tests that need their own clock replace it.
        builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new DatabasePrecisionTimeProvider(TimeProvider.System)));

        // The CareBridge.CareManagement meter. ServiceDefaults exports every CareBridge.* meter and ActivitySource.
        builder.Services.AddSingleton<CareManagementMetrics>();

        // The care-plan templates embedded in CareManagement.Domain, loaded and validated once, here: a broken template
        // stops the host at start-up (CarePlanTemplateException) instead of failing the first intake.
        builder.Services.AddSingleton(CarePlanTemplateCatalog.LoadEmbedded());

        // The created_by and updated_by audit columns record the subject (sub) of the validated token, never a value from
        // the request (ADR-018 §3).
        builder.Services.AddScoped<IAuditActorAccessor, CurrentActorAuditAccessor>();

        return builder;
    }

    private static bool IsBuildTimeOpenApiGeneration =>
        Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
}
