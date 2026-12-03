using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Security;
using CareManagement.Api.Features.GetCase;
using CareManagement.Api.Features.ListCases;
using CareManagement.Api.Features.OpenCase;
using CareManagement.Api.Features.TransitionCase;

namespace CareManagement.Api.Features;

/// <summary>
/// The single place where the context's vertical slices are registered. Each feature folder under Features/ holds its
/// endpoint, handler and validator; <c>Features/Shared</c> holds the case representation, the domain-error mapping and
/// the OpenAPI examples that the case slices share. Add a handler to <see cref="AddFeatures"/> and its endpoint to the
/// resource's endpoint group.
/// </summary>
internal static class FeatureRegistration
{
    public static IServiceCollection AddFeatures(this IServiceCollection services)
    {
        // Enums travel as camelCase names (status "onHold", kind "phoneCall"), never as numbers: the OpenAPI document
        // lists the names, and the SPA's generated types are string unions.
        services.ConfigureHttpJsonOptions(json =>
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false)));

        services.AddScoped<OpenCaseHandler>();
        services.AddScoped<ListCasesHandler>();
        services.AddScoped<GetCaseHandler>();
        services.AddScoped<TransitionCaseHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapFeatures(this IEndpointRouteBuilder app)
    {
        // /api/v1, OpenAPI document "v1". A breaking change gets a new MapApiVersion(2) group and
        // AddCareBridgeOpenApiDocument("v2"); v1 keeps working until its clients have moved.
        var v1 = app.MapApiVersion(1);
        v1.MapEndpointGroup<CasesEndpointGroup>();
        return app;
    }
}

/// <summary>The <c>/api/v1/cases</c> resource: one line per slice, with the permission it requires.</summary>
internal sealed class CasesEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/cases";

    public static string Tag => "Cases";

    public static void MapEndpoints(RouteGroupBuilder group)
    {
        // Every endpoint requires exactly one permission (ADR-018 §3 and §4), declared here, next to its route, and has a
        // row in tests/CareManagement.Api.Tests/Security/AuthorizationMatrixTests.cs. Intake opens the case and activates
        // its plan as one use case, so it needs cases.write alone.
        group.MapEndpoint<OpenCaseEndpoint>().RequirePermission(Permissions.Cases.Write);
        group.MapEndpoint<ListCasesEndpoint>().RequirePermission(Permissions.Cases.Read);
        group.MapEndpoint<GetCaseEndpoint>().RequirePermission(Permissions.Cases.Read);
        group.MapEndpoint<TransitionCaseEndpoint>().RequirePermission(Permissions.Cases.Write);
    }
}
