using System.Reflection;
using CareBridge.BuildingBlocks.Data.Auditing;
using CareBridge.BuildingBlocks.Messaging;
using SampleContext.Api.Infrastructure.Persistence;
using SampleContext.Api.Infrastructure.Security;
using SampleContext.Api.Infrastructure.Telemetry;
using SampleContext.Contracts;
using Wolverine;

namespace SampleContext.Api.Infrastructure;

/// <summary>Registers the context's infrastructure: persistence, messaging, telemetry and the audit actor.</summary>
internal static class InfrastructureHostingExtensions
{
    /// <summary>
    /// The context name in kebab case: the Wolverine service name and the context's Service Bus subscription name. The
    /// AppHost uses the same name in <c>AddCareBridgeContext</c>, which makes <c>sample-context-db</c> the connection
    /// name of the database (<see cref="SampleContextDbContext.ConnectionName"/>).
    /// </summary>
    public const string ContextName = "sample-context";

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
                [$"ConnectionStrings:{SampleContextDbContext.ConnectionName}"] = "Host=localhost;Database=openapi",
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
        // (docs/developer/messaging.md). Add .Subscribe<TEvent>() for every event the context consumes, with a
        // Wolverine handler for it in this assembly, and declare the subscription in the AppHost.
        builder.AddCareBridgeMessaging<SampleContextDbContext>(ContextName, SampleContextDbContext.ConnectionName, messaging => messaging
            .Publish<ExampleItemOpened>());

        if (buildTimeOpenApi)
        {
            // ...and Wolverine must not open the placeholders when the generator starts the host.
            builder.Services.DisableAllWolverineMessagePersistence();
            builder.Services.DisableAllExternalWolverineTransports();
        }

        // The CareBridge.SampleContext meter. ServiceDefaults exports every CareBridge.* meter and ActivitySource.
        builder.Services.AddSingleton<SampleContextMetrics>();

        // The created_by and updated_by audit columns record the subject (sub) of the validated token, never a value from
        // the request (ADR-018 §3).
        builder.Services.AddScoped<IAuditActorAccessor, CurrentActorAuditAccessor>();

        return builder;
    }

    private static bool IsBuildTimeOpenApiGeneration =>
        Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
}
