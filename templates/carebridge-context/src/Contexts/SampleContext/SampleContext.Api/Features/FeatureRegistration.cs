using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Security;
using SampleContext.Api.Features.GetExampleItem;
using SampleContext.Api.Features.OpenExampleItem;

namespace SampleContext.Api.Features;

/// <summary>
/// The single place where the context's vertical slices are registered. Each feature folder under
/// Features/ holds its endpoint, handler and validator; add its handler to <see cref="AddFeatures"/> and its
/// endpoint to the resource's endpoint group.
/// </summary>
internal static class FeatureRegistration
{
    public static IServiceCollection AddFeatures(this IServiceCollection services)
    {
        services.AddScoped<OpenExampleItemHandler>();
        services.AddScoped<GetExampleItemHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapFeatures(this IEndpointRouteBuilder app)
    {
        // /api/v1, OpenAPI document "v1". A breaking change gets a new MapApiVersion(2) group and
        // AddCareBridgeOpenApiDocument("v2"); v1 keeps working until its clients have moved.
        var v1 = app.MapApiVersion(1);
        v1.MapEndpointGroup<ExampleItemsEndpointGroup>();
        return app;
    }
}

/// <summary>The <c>/api/v1/example-items</c> resource: one line per slice, with the permission it requires.</summary>
internal sealed class ExampleItemsEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/example-items";

    public static string Tag => "ExampleItems";

    public static void MapEndpoints(RouteGroupBuilder group)
    {
        // Every endpoint requires exactly one permission (ADR-018 §3), declared here, next to its route. A new slice
        // without one fails the completeness test (tests/SampleContext.Api.Tests/Security). The template is not a real
        // context, so it borrows the cases permissions; a generated context uses the permissions of its own area in
        // ADR-018 §4 and updates the matrix in AuthorizationMatrixTests to match.
        group.MapEndpoint<OpenExampleItemEndpoint>().RequirePermission(Permissions.Cases.Write);
        group.MapEndpoint<GetExampleItemEndpoint>().RequirePermission(Permissions.Cases.Read);
    }
}
