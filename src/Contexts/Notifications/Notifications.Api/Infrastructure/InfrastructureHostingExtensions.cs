using System.Reflection;
using CareBridge.BuildingBlocks.Data.Auditing;
using CareBridge.BuildingBlocks.Messaging;
using Coordination.Contracts;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Monitoring.Contracts;
using Notifications.Api.Features.DeliverEmail;
using Notifications.Api.Infrastructure.Email;
using Notifications.Api.Infrastructure.Persistence;
using Notifications.Api.Infrastructure.Security;
using Notifications.Api.Infrastructure.Telemetry;
using Notifications.Contracts;
using Wolverine;

namespace Notifications.Api.Infrastructure;

/// <summary>Registers the context's infrastructure: persistence, messaging, telemetry and the audit actor.</summary>
internal static class InfrastructureHostingExtensions
{
    /// <summary>
    /// The context name in kebab case: the Wolverine service name and the context's Service Bus subscription name. The
    /// AppHost uses the same name in <c>AddCareBridgeContext</c>, which makes <c>notifications-db</c> the connection
    /// name of the database (<see cref="NotificationsDbContext.ConnectionName"/>).
    /// </summary>
    public const string ContextName = "notifications";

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
                [$"ConnectionStrings:{NotificationsDbContext.ConnectionName}"] = "Host=localhost;Database=openapi",
                ["ConnectionStrings:messaging"] = "Endpoint=sb://localhost;SharedAccessKeyName=openapi;SharedAccessKey=openapi;UseDevelopmentEmulator=true",
                [$"ConnectionStrings:{EmailOptions.SmtpConnectionName}"] = "Endpoint=smtp://localhost:1025",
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
        // (docs/developer/messaging.md). Notifications publishes notification-sent, consumes monitoring's alert-raised and
        // alert-escalated (AlertEventsHandler) and coordination's appointment-missed (AppointmentEventsHandler), through
        // its subscriptions declared in the AppHost, and sends e-mail from the durable local queue email-delivery, after
        // the notifications are committed.
        builder.AddCareBridgeMessaging<NotificationsDbContext>(ContextName, NotificationsDbContext.ConnectionName, messaging => messaging
            .Publish<NotificationSent>()
            .Subscribe<AlertRaised>()
            .Subscribe<AlertEscalated>()
            .Subscribe<AppointmentMissed>()
            .ConfigureWolverine(EmailDeliveryQueue.Configure));

        if (buildTimeOpenApi)
        {
            // ...and Wolverine must not open the placeholders when the generator starts the host.
            builder.Services.DisableAllWolverineMessagePersistence();
            builder.Services.DisableAllExternalWolverineTransports();
        }

        // Timestamps at PostgreSQL's precision (microseconds), so the inbox cursor compares the values the database holds.
        builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new DatabasePrecisionTimeProvider(TimeProvider.System)));

        // The e-mail channel: SMTP to Mailpit by default, Azure Communication Services behind Notifications:Email:Provider.
        builder.AddEmail();

        // The CareBridge.Notifications meter. ServiceDefaults exports every CareBridge.* meter and ActivitySource.
        builder.Services.AddSingleton<NotificationsMetrics>();

        // The created_by and updated_by audit columns record the subject (sub) of the validated token, never a value from
        // the request (ADR-018 §3).
        builder.Services.AddScoped<IAuditActorAccessor, CurrentActorAuditAccessor>();

        return builder;
    }

    private static bool IsBuildTimeOpenApiGeneration =>
        Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
}
