using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Security;
using CareManagement.Api.Features.AdvanceMilestones;
using CareManagement.Api.Features.CompleteMilestone;
using CareManagement.Api.Features.Fhir;
using CareManagement.Api.Features.GetCarePlan;
using CareManagement.Api.Features.GetCase;
using CareManagement.Api.Features.ListCases;
using CareManagement.Api.Features.OpenCase;
using CareManagement.Api.Features.Shared;
using CareManagement.Api.Features.SkipMilestone;
using CareManagement.Api.Features.TransitionCase;

namespace CareManagement.Api.Features;

/// <summary>
/// The single place where the context's vertical slices are registered. Each feature folder under Features/ holds its
/// endpoint, handler and validator; <c>Features/Shared</c> holds the case and care-plan representations, the milestone
/// command runner, the domain-error mapping and the OpenAPI examples that the slices share. <c>AdvanceMilestones</c> is the
/// one slice without an endpoint: the milestone scheduler, a hosted service. Add a handler to <see cref="AddFeatures"/> and
/// its endpoint to the resource's endpoint group. The FHIR R4 facade (ADR-022) sits next to the REST API: <c>Features/Fhir</c>
/// holds what its endpoints share (FHIR JSON, OperationOutcome, the CapabilityStatement) and <c>Features/FhirIntake</c>
/// the discharge Bundle intake, which runs the same intake use case as <c>POST /api/v1/cases</c>.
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

        services.AddScoped<GetCarePlanHandler>();
        services.AddScoped<MilestoneCommandRunner>();
        services.AddScoped<CompleteMilestoneHandler>();
        services.AddScoped<SkipMilestoneHandler>();

        // The FHIR R4 facade (ADR-022): intake of a discharge Bundle and the capability statement, at /fhir/r4.
        services.AddFhirFacade();

        // The milestone scheduler (CareManagement:MilestoneScheduler): Pending to Due on the due date, Due to Missed after
        // the grace period, on every replica, under optimistic concurrency. A setting out of range stops the host at start.
        services.AddOptions<MilestoneSchedulerOptions>()
            .BindConfiguration(MilestoneSchedulerOptions.SectionName)
            .Validate(
                scheduler => scheduler.IsValid(),
                $"{MilestoneSchedulerOptions.SectionName}: Interval is 1 second to 1 day, GracePeriodDays 0 to 30, BatchSize 1 to 500.")
            .ValidateOnStart();
        services.AddScoped<DueMilestonesQuery>();
        services.AddScoped<AdvanceCarePlanHandler>();
        services.AddSingleton<MilestoneScheduler>();
        services.AddHostedService<MilestoneSchedulerService>();
        return services;
    }

    public static IEndpointRouteBuilder MapFeatures(this IEndpointRouteBuilder app)
    {
        // /api/v1, OpenAPI document "v1". A breaking change gets a new MapApiVersion(2) group and
        // AddCareBridgeOpenApiDocument("v2"); v1 keeps working until its clients have moved.
        var v1 = app.MapApiVersion(1);
        v1.MapEndpointGroup<CasesEndpointGroup>();
        v1.MapEndpointGroup<CarePlanEndpointGroup>();

        // /fhir/r4, outside the versioned REST API and its OpenAPI document.
        app.MapFhirFacade();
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

/// <summary>
/// The <c>/api/v1/cases/{id}/care-plan</c> resource, a case's current care plan and its milestones: one line per slice,
/// with the permission it requires.
/// </summary>
internal sealed class CarePlanEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/cases/{id:guid}/care-plan";

    public static string Tag => "CarePlans";

    public static void MapEndpoints(RouteGroupBuilder group)
    {
        // ADR-018 §4: reading care plans and milestones needs careplans.read; completing or skipping a milestone
        // careplans.write. Each has a row in tests/CareManagement.Api.Tests/Security/AuthorizationMatrixTests.cs.
        group.MapEndpoint<GetCarePlanEndpoint>().RequirePermission(Permissions.CarePlans.Read);
        group.MapEndpoint<CompleteMilestoneEndpoint>().RequirePermission(Permissions.CarePlans.Write);
        group.MapEndpoint<SkipMilestoneEndpoint>().RequirePermission(Permissions.CarePlans.Write);
    }
}
