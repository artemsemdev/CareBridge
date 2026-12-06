using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Fhir;
using CareBridge.BuildingBlocks.Security;
using Monitoring.Api.Features.AcknowledgeAlert;
using Monitoring.Api.Features.BatchAcknowledgeAlerts;
using Monitoring.Api.Features.EscalateAlerts;
using Monitoring.Api.Features.EvaluateRules;
using Monitoring.Api.Features.FhirExport;
using Monitoring.Api.Features.GetAlert;
using Monitoring.Api.Features.GetObservation;
using Monitoring.Api.Features.ListAlerts;
using Monitoring.Api.Features.ListCaseObservations;
using Monitoring.Api.Features.ListObservationTypes;
using Monitoring.Api.Features.RaiseAlerts;
using Monitoring.Api.Features.RecordObservation;
using Monitoring.Api.Features.RecordObservationBatch;
using Monitoring.Api.Features.ResolveAlert;
using Monitoring.Api.Features.Shared;
using Monitoring.Api.Features.SummarizeAlerts;
using Monitoring.Domain.Rules;

namespace Monitoring.Api.Features;

/// <summary>
/// The single place where the context's vertical slices are registered. Each feature folder under Features/ holds its
/// endpoint and handler (<c>EvaluateRules</c> holds a message handler and the rules' port instead, <c>RaiseAlerts</c> the
/// port's implementation, <c>EscalateAlerts</c> the scheduled escalation, <c>RaiseMissedMilestoneAlerts</c> the handler
/// of care-management's <c>milestone-missed</c>, which Wolverine discovers); <c>Features/Shared</c> holds the observation
/// and alert representations, the ingestion path that both record slices share (<see cref="ObservationIngestion"/>), the
/// alert command runner (<see cref="AlertCommandRunner"/>), the domain-error mapping and the OpenAPI examples. Add a
/// handler to <see cref="AddFeatures"/> and its endpoint to the resource's endpoint group. <c>FhirExport</c> is the
/// read-only FHIR R4 export of observations at <c>/fhir/r4/Observation</c> (#115, ADR-022), outside the REST API.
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
        // (#72) implements: RuleHitAlerting de-duplicates them into alerts.
        services.AddSingleton(RuleCatalog.LoadEmbedded());
        services.AddScoped<RuleEvaluationQueue>();
        // A plain type registration, never a factory lambda: Wolverine generates the handler's code from it and refuses
        // to locate an opaque factory at run time.
        services.AddScoped<IRuleHitHandler, RuleHitAlerting>();

        // The alert lifecycle (#72): the SLA and the de-duplication window, validated at startup; the entry point of
        // missed-milestone alerts, which MilestoneMissedHandler calls (#71); the scheduled escalation; and the triage slices.
        services.AddOptions<AlertOptions>()
            .BindConfiguration(AlertOptions.SectionName)
            .Validate(options => options.IsValid(), AlertOptions.ValidationMessage)
            .ValidateOnStart();
        services.AddScoped<MissedMilestoneAlerting>();
        services.AddScoped<AlertEscalator>();
        services.AddScoped<AlertCommandRunner>();
        services.AddScoped<GetAlertHandler>();
        services.AddScoped<ListAlertsHandler>();
        services.AddScoped<BatchAcknowledgeAlertsHandler>();
        services.AddScoped<SummarizeAlertsHandler>();

        services.AddScoped<ObservationIngestion>();
        services.AddScoped<RecordObservationHandler>();
        services.AddScoped<RecordObservationBatchHandler>();
        services.AddScoped<GetObservationHandler>();
        services.AddScoped<ListCaseObservationsHandler>();

        // The FHIR R4 export of observations (#115): OperationOutcome errors under /fhir/r4, and the Observation source.
        services.AddCareBridgeFhir();
        services.AddScoped<ObservationFhirSource>();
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
        v1.MapEndpointGroup<AlertsEndpointGroup>();
        v1.MapEndpointGroup<AlertBatchAcknowledgeEndpointGroup>();
        v1.MapEndpointGroup<AlertSummaryEndpointGroup>();

        // /fhir/r4/Observation, outside the versioned REST API and its OpenAPI document (ADR-022). The read and the search
        // need observations.read, as GET /api/v1/observations/{id} does; each has a row in
        // tests/Monitoring.Api.Tests/Security/AuthorizationMatrixTests.cs.
        app.MapCareBridgeFhir().MapFhirExport<ObservationFhirSource>();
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

/// <summary>
/// The <c>/api/v1/alerts</c> resource: the triage queue. Reading needs <c>alerts.read</c>; acknowledging and resolving
/// need <c>alerts.triage</c> (ADR-018 §4: coordinators and clinicians triage, the operations manager only reads).
/// </summary>
internal sealed class AlertsEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/alerts";

    public static string Tag => "Alerts";

    public static void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapEndpoint<ListAlertsEndpoint>().RequirePermission(Permissions.Alerts.Read);
        group.MapEndpoint<GetAlertEndpoint>().RequirePermission(Permissions.Alerts.Read);
        group.MapEndpoint<AcknowledgeAlertEndpoint>().RequirePermission(Permissions.Alerts.Triage);
        group.MapEndpoint<ResolveAlertEndpoint>().RequirePermission(Permissions.Alerts.Triage);
    }
}

/// <summary>The <c>/api/v1/alerts:batchAcknowledge</c> action (AIP-136), a group of its own like <c>:batch</c>.</summary>
internal sealed class AlertBatchAcknowledgeEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/alerts:batchAcknowledge";

    public static string Tag => "Alerts";

    public static void MapEndpoints(RouteGroupBuilder group) =>
        group.MapEndpoint<BatchAcknowledgeAlertsEndpoint>().RequirePermission(Permissions.Alerts.Triage);
}

/// <summary>The <c>/api/v1/alerts:summarize</c> action (AIP-136): the counters of the triage queue.</summary>
internal sealed class AlertSummaryEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/alerts:summarize";

    public static string Tag => "Alerts";

    public static void MapEndpoints(RouteGroupBuilder group) =>
        group.MapEndpoint<SummarizeAlertsEndpoint>().RequirePermission(Permissions.Alerts.Read);
}
