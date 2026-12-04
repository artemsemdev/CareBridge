using System.Reflection;
using Audit.Api.Features.RecordEvents;
using Audit.Api.Infrastructure.Persistence;
using Audit.Api.Infrastructure.Security;
using Audit.Api.Infrastructure.Telemetry;
using CareBridge.BuildingBlocks.Data.Auditing;
using CareBridge.BuildingBlocks.Messaging;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wolverine;

namespace Audit.Api.Infrastructure;

/// <summary>Registers the context's infrastructure: persistence, messaging, telemetry and the audit actor.</summary>
internal static class InfrastructureHostingExtensions
{
    /// <summary>
    /// The context name in kebab case: the Wolverine service name and the context's Service Bus subscription name. The
    /// AppHost uses the same name in <c>AddCareBridgeContext</c>, which makes <c>audit-db</c> the connection
    /// name of the database (<see cref="AuditDbContext.ConnectionName"/>).
    /// </summary>
    public const string ContextName = "audit";

    public static IHostApplicationBuilder AddInfrastructure(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var buildTimeOpenApi = IsBuildTimeOpenApiGeneration;
        if (buildTimeOpenApi)
        {
            // The build-time OpenAPI generator (Microsoft.Extensions.ApiDescription.Server) runs Program.cs, and starts
            // the host, without the AppHost: no connection strings, no identity provider, no database, no broker.
            // Placeholders that carry no credentials keep every registration, and so the generated document, the same as
            // in a real run. The host's logs (Wolverine starting up, the dead-letter monitor without a message store) would only clutter the build.
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{AuditDbContext.ConnectionName}"] = "Host=localhost;Database=openapi",
                ["ConnectionStrings:messaging"] = "Endpoint=sb://localhost;SharedAccessKeyName=openapi;SharedAccessKey=openapi;UseDevelopmentEmulator=true",
                // The security building block refuses to start without its trust settings; the generator sends no request.
                ["CareBridge:Security:Authority"] = "https://identity.invalid/realms/openapi",
                ["CareBridge:Security:Audience"] = "openapi",
                ["CareBridge:Security:AuthorizedParty"] = "openapi",
                ["Logging:LogLevel:Default"] = "None",
                ["Logging:LogLevel:Microsoft.AspNetCore"] = "None",
            });
        }

        // The DbContext (through AddCareBridgeDbContext), Wolverine over Service Bus and the durable inbox in the context's
        // database (docs/developer/messaging.md). Audit publishes nothing and consumes every integration event of every
        // other context and the BFF's access events (AuditedEvents: the audit subscription of each topic, declared in
        // the AppHost), all through one handler, AuditEventsHandler, which appends to the hash chain.
        builder.AddCareBridgeMessaging<AuditDbContext>(ContextName, AuditDbContext.ConnectionName, messaging => messaging
            .SubscribeToAll());

        if (buildTimeOpenApi)
        {
            // ...and Wolverine must not open the placeholders when the generator starts the host.
            builder.Services.DisableAllWolverineMessagePersistence();
            builder.Services.DisableAllExternalWolverineTransports();
        }

        // Timestamps at PostgreSQL's precision (microseconds): a record's hash covers the instants the database returns.
        builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new DatabasePrecisionTimeProvider(TimeProvider.System)));

        // The chain's appender, and a readiness check that warns when the API's database role could change records.
        builder.Services.AddScoped<AuditAppender>();
        builder.Services.AddHealthChecks().AddCheck<AppendOnlyHealthCheck>(AppendOnlyHealthCheck.Name);

        // The CareBridge.Audit meter. ServiceDefaults exports every CareBridge.* meter and ActivitySource.
        builder.Services.AddSingleton<AuditMetrics>();

        // The created_by and updated_by audit columns of the building block record the subject (sub) of the validated
        // token, never a value from the request (ADR-018 §3). The audit record opts out of them (it is never updated), but
        // the accessor stays registered for the interceptor.
        builder.Services.AddScoped<IAuditActorAccessor, CurrentActorAuditAccessor>();

        return builder;
    }

    private static bool IsBuildTimeOpenApiGeneration =>
        Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
}
