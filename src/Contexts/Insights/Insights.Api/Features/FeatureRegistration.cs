using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Security;
using Insights.Api.Features.GetAlertStats;
using Insights.Api.Features.GetCaseTimeline;
using Insights.Api.Features.GetDashboard;
using Insights.Api.Features.GetTaskSla;
using Insights.Api.Features.GetWorkload;

namespace Insights.Api.Features;

/// <summary>
/// The single place where the context's vertical slices are registered. Each feature folder under Features/ holds its
/// endpoint and handler; add its handler to <see cref="AddFeatures"/> and its endpoint to the resource's endpoint group.
/// The consumer of the integration events (Features/ProjectEvents) is registered with the infrastructure.
/// </summary>
internal static class FeatureRegistration
{
    public static IServiceCollection AddFeatures(this IServiceCollection services)
    {
        // Enums travel as camelCase names, never as numbers: the OpenAPI document lists the names, and the SPA's
        // generated types are string unions.
        services.ConfigureHttpJsonOptions(json =>
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false)));

        services.AddScoped<GetDashboardHandler>();
        services.AddScoped<GetCaseTimelineHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapFeatures(this IEndpointRouteBuilder app)
    {
        // /api/v1, OpenAPI document "v1". A breaking change gets a new MapApiVersion(2) group and
        // AddCareBridgeOpenApiDocument("v2"); v1 keeps working until its clients have moved.
        var v1 = app.MapApiVersion(1);
        v1.MapEndpointGroup<InsightsEndpointGroup>();
        return app;
    }
}

/// <summary>
/// The <c>/api/v1/insights</c> resource: the dashboard, the charts and the case timelines, all read from the projections.
/// Every endpoint requires <c>insights.read</c> (ADR-018 §4: Cora, Dr. Lee and Omar; not Ava, the auditor).
/// </summary>
internal sealed class InsightsEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/insights";

    public static string Tag => "Insights";

    public static void MapEndpoints(RouteGroupBuilder group)
    {
        // Every endpoint requires exactly one permission (ADR-018 §3 and §4), declared here, next to its route, and has a
        // row in tests/Insights.Api.Tests/Security/AuthorizationMatrixTests.cs.
        group.MapEndpoint<GetDashboardEndpoint>().RequirePermission(Permissions.Insights.Read);
        group.MapEndpoint<GetCaseTimelineEndpoint>().RequirePermission(Permissions.Insights.Read);
        group.MapEndpoint<GetAlertStatsEndpoint>().RequirePermission(Permissions.Insights.Read);
        group.MapEndpoint<GetTaskSlaEndpoint>().RequirePermission(Permissions.Insights.Read);
        group.MapEndpoint<GetWorkloadEndpoint>().RequirePermission(Permissions.Insights.Read);
    }
}
