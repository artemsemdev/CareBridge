using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Security;
using Microsoft.Extensions.Options;
using Notifications.Api.Features.CountUnreadNotifications;
using Notifications.Api.Features.DeliverEmail;
using Notifications.Api.Features.GetNotification;
using Notifications.Api.Features.ListNotifications;
using Notifications.Api.Features.MarkAllNotificationsRead;
using Notifications.Api.Features.MarkNotificationRead;
using Notifications.Api.Features.Notify;
using Notifications.Api.Infrastructure.Templates;
using Notifications.Domain.Common;
using Notifications.Domain.Routing;

namespace Notifications.Api.Features;

/// <summary>
/// The single place where the context's vertical slices are registered. Each feature folder under Features/ holds its
/// endpoint and handler; add its handler to <see cref="AddFeatures"/> and its endpoint to the resource's endpoint group.
/// </summary>
internal static class FeatureRegistration
{
    public static IServiceCollection AddFeatures(this IServiceCollection services)
    {
        // Enums travel as camelCase names, never as numbers: the OpenAPI document lists the names, and the SPA's
        // generated types are string unions.
        services.ConfigureHttpJsonOptions(json =>
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false)));

        // Routing (rules and recipients) and links, from configuration and validated at start-up: a broken rule, an
        // unknown role or a recipient without the address a rule needs stops the host with every problem listed.
        services.AddOptions<NotificationRoutingOptions>()
            .BindConfiguration(NotificationRoutingOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<NotificationRoutingOptions>, RoutingOptionsValidator>();
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<NotificationRoutingOptions>>().Value.ToPolicy() switch
        {
            RoutingPolicy policy => policy,
            DomainError error => throw new OptionsValidationException(NotificationRoutingOptions.SectionName, typeof(NotificationRoutingOptions), [error.ToString()]),
        });
        services.AddOptions<NotificationLinkOptions>()
            .BindConfiguration(NotificationLinkOptions.SectionName)
            .Validate(options => options.IsValid(), "Notifications:Links:SpaBaseUrl must be an absolute http or https URL.")
            .ValidateOnStart();

        // The templates, loaded and checked once: a missing template or one that names a field outside the PHI
        // allow-list stops the host.
        services.AddSingleton(NotificationTemplates.LoadEmbedded());

        // The consumer of the alert and appointment events, and the e-mail channel's attempts from the durable local queue.
        services.AddScoped<Notifier>();
        services.AddScoped<EmailDispatcher>();

        // The inbox slices that have a handler of their own.
        services.AddScoped<ListNotificationsHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapFeatures(this IEndpointRouteBuilder app)
    {
        // /api/v1, OpenAPI document "v1". A breaking change gets a new MapApiVersion(2) group and
        // AddCareBridgeOpenApiDocument("v2"); v1 keeps working until its clients have moved.
        var v1 = app.MapApiVersion(1);
        v1.MapEndpointGroup<NotificationsEndpointGroup>();
        v1.MapEndpointGroup<NotificationsCountUnreadEndpointGroup>();
        v1.MapEndpointGroup<NotificationsMarkAllReadEndpointGroup>();
        return app;
    }

    /// <summary>Checks the routing settings by building the policy, and lists every problem.</summary>
    private sealed class RoutingOptionsValidator : IValidateOptions<NotificationRoutingOptions>
    {
        public ValidateOptionsResult Validate(string? name, NotificationRoutingOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            return options.ToPolicy().Error is DomainError.ValidationFailed failed
                ? ValidateOptionsResult.Fail($"{NotificationRoutingOptions.SectionName}: {failed.Problem}")
                : ValidateOptionsResult.Success;
        }
    }
}

/// <summary>
/// The <c>/api/v1/notifications</c> resource: the caller's in-app inbox. Every endpoint requires
/// <c>notifications.inbox</c> (ADR-018 §4: Cora, Dr. Lee, Omar and Ava) and serves only the caller's own notifications.
/// </summary>
internal sealed class NotificationsEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/notifications";

    public static string Tag => "Notifications";

    public static void MapEndpoints(RouteGroupBuilder group)
    {
        // Every endpoint requires exactly one permission (ADR-018 §3 and §4), declared here, next to its route, and has a
        // row in tests/Notifications.Api.Tests/Security/AuthorizationMatrixTests.cs.
        group.MapEndpoint<ListNotificationsEndpoint>().RequirePermission(Permissions.Notifications.Inbox);
        group.MapEndpoint<GetNotificationEndpoint>().RequirePermission(Permissions.Notifications.Inbox);
        group.MapEndpoint<MarkNotificationReadEndpoint>().RequirePermission(Permissions.Notifications.Inbox);
    }
}

/// <summary><c>GET /api/v1/notifications:countUnread</c>, a read-only custom method on the collection (AIP-136).</summary>
internal sealed class NotificationsCountUnreadEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/notifications:countUnread";

    public static string Tag => "Notifications";

    public static void MapEndpoints(RouteGroupBuilder group) =>
        group.MapEndpoint<CountUnreadNotificationsEndpoint>().RequirePermission(Permissions.Notifications.Inbox);
}

/// <summary><c>POST /api/v1/notifications:markAllRead</c>, a custom method on the collection (AIP-136).</summary>
internal sealed class NotificationsMarkAllReadEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/notifications:markAllRead";

    public static string Tag => "Notifications";

    public static void MapEndpoints(RouteGroupBuilder group) =>
        group.MapEndpoint<MarkAllNotificationsReadEndpoint>().RequirePermission(Permissions.Notifications.Inbox);
}
