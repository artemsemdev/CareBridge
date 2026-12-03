using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Security;
using Monitoring.Api.Features.EvaluateRules;
using Monitoring.Api.Features.GetObservation;
using Monitoring.Api.Features.ListCaseObservations;
using Monitoring.Api.Features.ListObservationTypes;
using Monitoring.Api.Features.RecordObservation;
using Monitoring.Api.Features.RecordObservationBatch;
using Monitoring.Api.Features.Shared;
using Monitoring.Domain.Rules;

namespace Monitoring.Api.Features;

/// <summary>
/// The single place where the context's vertical slices are registered. Each feature folder under Features/ holds its
/// endpoint and handler (<c>EvaluateRules</c> holds a message handler and the rules' port instead);
/// <c>Features/Shared</c> holds the observation representation, the ingestion path that both record slices share
/// (<see cref="ObservationIngestion"/>), the domain-error mapping and the OpenAPI examples. Add a handler to
/// <see cref="AddFeatures"/> and its endpoint to the resource's endpoint group.
/// </summary>
internal static class FeatureRegistration
{
    public static IServiceCollection AddFeatures(this IServiceCollection services)
    {
        // Enums travel as camelCase names (source "manual"), never as numbers: the OpenAPI document lists the names, and
        // the SPA's generated types are string unions.
        services.ConfigureHttpJsonOptions(json =>
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false)));

        // The rules (#70), loaded once and validated at startup: a broken definition stops the host. Ingestion stages
        // their evaluation on the durable local queue; the handler hands the hits to the port, which the alert lifecycle
        // (#72) implements. Until then LoggingRuleHitHandler logs and counts them.
        services.AddSingleton(RuleCatalog.LoadEmbedded());
        services.AddScoped<RuleEvaluationQueue>();
        services.AddScoped<IRuleHitHandler, LoggingRuleHitHandler>();

        services.AddScoped<ObservationIngestion>();
        services.AddScoped<RecordObservationHandler>();
        services.AddScoped<RecordObservationBatchHandler>();
        services.AddScoped<GetObservationHandler>();
        services.AddScoped<ListCaseObservationsHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapFeatures(this IEndpointRouteBuilder app)
    {
        // /api/v1, OpenAPI document "v1". A breaking change gets a new MapApiVersion(2) group and
        // AddCareBridgeOpenApiDocument("v2"); v1 keeps working until its clients have moved.
        var v1 = app.MapApiVersion(1);
        v1.MapEndpointGroup<ObservationsEndpointGroup>();
        v1.MapEndpointGroup<ObservationBatchEndpointGroup>();
        v1.MapEndpointGroup<CaseObservationsEndpointGroup>();
        v1.MapEndpointGroup<ObservationTypesEndpointGroup>();
        return app;
    }
}

/// <summary>The <c>/api/v1/observations</c> resource: one line per slice, with the permission it requires.</summary>
internal sealed class ObservationsEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/observations";

    public static string Tag => "Observations";

    public static void MapEndpoints(RouteGroupBuilder group)
    {
        // Every endpoint requires exactly one permission (ADR-018 §3 and §4), declared here, next to its route, and has a
        // row in tests/Monitoring.Api.Tests/Security/AuthorizationMatrixTests.cs.
        group.MapEndpoint<RecordObservationEndpoint>().RequirePermission(Permissions.Observations.Record);
        group.MapEndpoint<GetObservationEndpoint>().RequirePermission(Permissions.Observations.Read);
    }
}

/// <summary>
/// The <c>/api/v1/observations:batch</c> action, a group of its own because a route group cannot join <c>:batch</c> to
/// its prefix without a slash.
/// </summary>
internal sealed class ObservationBatchEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/observations:batch";

    public static string Tag => "Observations";

    public static void MapEndpoints(RouteGroupBuilder group) =>
        group.MapEndpoint<RecordObservationBatchEndpoint>().RequirePermission(Permissions.Observations.Record);
}

/// <summary>The <c>/api/v1/observation-types</c> resource: the observation catalog and the rules that evaluate it.</summary>
internal sealed class ObservationTypesEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/observation-types";

    public static string Tag => "ObservationTypes";

    public static void MapEndpoints(RouteGroupBuilder group) =>
        group.MapEndpoint<ListObservationTypesEndpoint>().RequirePermission(Permissions.Observations.Read);
}

/// <summary>The <c>/api/v1/cases/{caseId}/observations</c> resource: a case's readings.</summary>
internal sealed class CaseObservationsEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/cases/{caseId:guid}/observations";

    public static string Tag => "Observations";

    public static void MapEndpoints(RouteGroupBuilder group) =>
        group.MapEndpoint<ListCaseObservationsEndpoint>().RequirePermission(Permissions.Observations.Read);
}
