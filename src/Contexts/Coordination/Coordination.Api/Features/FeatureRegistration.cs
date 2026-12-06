using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Fhir;
using CareBridge.BuildingBlocks.Security;
using Coordination.Api.Features.AppointmentSettings;
using Coordination.Api.Features.AssignTask;
using Coordination.Api.Features.CreateAlertTasks;
using Coordination.Api.Features.CreateAppointment;
using Coordination.Api.Features.CreateTask;
using Coordination.Api.Features.DetectMissedAppointments;
using Coordination.Api.Features.FhirExport;
using Coordination.Api.Features.GetAppointment;
using Coordination.Api.Features.GetTask;
using Coordination.Api.Features.ListAppointments;
using Coordination.Api.Features.ListTasks;
using Coordination.Api.Features.Shared;
using Coordination.Api.Features.SummarizeTasks;
using Coordination.Api.Features.TaskSettings;
using Coordination.Api.Features.TransitionAppointment;
using Coordination.Api.Features.TransitionTask;

namespace Coordination.Api.Features;

/// <summary>
/// The single place where the context's vertical slices are registered. Each feature folder under Features/ holds its
/// endpoint and handler (<c>CreateAlertTasks</c> holds the handler of monitoring's <c>alert-raised</c>, which Wolverine
/// discovers, <c>TransitionTask</c> the five lifecycle commands, <c>TransitionAppointment</c> the four appointment commands,
/// <c>DetectMissedAppointments</c> the scheduled missed-appointment check and its durable local queue);
/// <c>Features/Shared</c> holds the task and appointment representations, their command runners
/// (<see cref="TaskCommandRunner"/>, <see cref="AppointmentCommandRunner"/>), the event mapping, the domain-error mapping
/// and the OpenAPI examples. Add a handler to <see cref="AddFeatures"/> and its endpoint to the resource's endpoint group.
/// <c>FhirExport</c> is the read-only FHIR R4 export of tasks at <c>/fhir/r4/Task</c> (#115, ADR-022), outside the REST API.
/// </summary>
internal static class FeatureRegistration
{
    public static IServiceCollection AddFeatures(this IServiceCollection services)
    {
        // Enums travel as camelCase names (status "inProgress"), never as numbers: the OpenAPI document lists the names,
        // and the SPA's generated types are string unions.
        services.ConfigureHttpJsonOptions(json =>
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false)));

        // The SLAs, the minimum alert severity and the due-soon window, validated at startup.
        services.AddOptions<TaskOptions>()
            .BindConfiguration(TaskOptions.SectionName)
            .Validate(options => options.IsValid(), TaskOptions.ValidationMessage)
            .ValidateOnStart();

        // Tasks from alerts (#77): the entry point AlertRaisedHandler calls.
        services.AddScoped<AlertTaskCreation>();

        services.AddScoped<TaskCommandRunner>();
        services.AddScoped<CreateTaskHandler>();
        services.AddScoped<GetTaskHandler>();
        services.AddScoped<ListTasksHandler>();
        services.AddScoped<SummarizeTasksHandler>();

        // Appointments (#78): the grace period of the missed-appointment check, validated at startup.
        services.AddOptions<AppointmentOptions>()
            .BindConfiguration(AppointmentOptions.SectionName)
            .Validate(options => options.IsValid(), AppointmentOptions.ValidationMessage)
            .ValidateOnStart();
        services.AddScoped<MissedAppointmentQueue>();
        services.AddScoped<MissedAppointmentDetector>();
        services.AddScoped<AppointmentCommandRunner>();
        services.AddScoped<CreateAppointmentHandler>();
        services.AddScoped<GetAppointmentHandler>();
        services.AddScoped<ListAppointmentsHandler>();

        // The FHIR R4 export of tasks (#115): OperationOutcome errors under /fhir/r4, and the Task source.
        services.AddCareBridgeFhir();
        services.AddScoped<TaskFhirSource>();
        return services;
    }

    public static IEndpointRouteBuilder MapFeatures(this IEndpointRouteBuilder app)
    {
        // /api/v1, OpenAPI document "v1". A breaking change gets a new MapApiVersion(2) group and
        // AddCareBridgeOpenApiDocument("v2"); v1 keeps working until its clients have moved.
        var v1 = app.MapApiVersion(1);
        v1.MapEndpointGroup<TasksEndpointGroup>();
        v1.MapEndpointGroup<TaskSummaryEndpointGroup>();
        v1.MapEndpointGroup<AppointmentsEndpointGroup>();

        // /fhir/r4/Task, outside the versioned REST API and its OpenAPI document (ADR-022). The read and the search need
        // coordination.read, as GET /api/v1/tasks does; each has a row in
        // tests/Coordination.Api.Tests/Security/AuthorizationMatrixTests.cs.
        app.MapCareBridgeFhir().MapFhirExport<TaskFhirSource>();
        return app;
    }
}

/// <summary>
/// The <c>/api/v1/tasks</c> resource: the work queue. Every endpoint requires exactly one permission (ADR-018 §3 and §4),
/// declared here, next to its route, with a row in tests/Coordination.Api.Tests/Security/AuthorizationMatrixTests.cs:
/// reading needs <c>coordination.read</c> (coordinators, clinicians, the operations manager); creating a task and moving
/// it through its lifecycle <c>coordination.write</c> (coordinators); assigning it <c>coordination.assign</c>
/// (coordinators and the operations manager).
/// </summary>
internal sealed class TasksEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/tasks";

    public static string Tag => "Tasks";

    public static void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapEndpoint<ListTasksEndpoint>().RequirePermission(Permissions.Coordination.Read);
        group.MapEndpoint<GetTaskEndpoint>().RequirePermission(Permissions.Coordination.Read);
        group.MapEndpoint<CreateTaskEndpoint>().RequirePermission(Permissions.Coordination.Write);
        group.MapEndpoint<StartTaskEndpoint>().RequirePermission(Permissions.Coordination.Write);
        group.MapEndpoint<CompleteTaskEndpoint>().RequirePermission(Permissions.Coordination.Write);
        group.MapEndpoint<DeferTaskEndpoint>().RequirePermission(Permissions.Coordination.Write);
        group.MapEndpoint<ReopenTaskEndpoint>().RequirePermission(Permissions.Coordination.Write);
        group.MapEndpoint<CancelTaskEndpoint>().RequirePermission(Permissions.Coordination.Write);
        group.MapEndpoint<AssignTaskEndpoint>().RequirePermission(Permissions.Coordination.Assign);
    }
}

/// <summary>The <c>/api/v1/tasks:summarize</c> action (AIP-136): the counters of the work queue.</summary>
internal sealed class TaskSummaryEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/tasks:summarize";

    public static string Tag => "Tasks";

    public static void MapEndpoints(RouteGroupBuilder group) =>
        group.MapEndpoint<SummarizeTasksEndpoint>().RequirePermission(Permissions.Coordination.Read);
}

/// <summary>
/// The <c>/api/v1/appointments</c> resource (#78). Every endpoint requires exactly one permission (ADR-018 §3 and §4), with
/// a row in tests/Coordination.Api.Tests/Security/AuthorizationMatrixTests.cs: reading needs <c>coordination.read</c>
/// (coordinators, clinicians, the operations manager); proposing an appointment and moving it through its lifecycle
/// <c>coordination.write</c> (coordinators).
/// </summary>
internal sealed class AppointmentsEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/appointments";

    public static string Tag => "Appointments";

    public static void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapEndpoint<ListAppointmentsEndpoint>().RequirePermission(Permissions.Coordination.Read);
        group.MapEndpoint<GetAppointmentEndpoint>().RequirePermission(Permissions.Coordination.Read);
        group.MapEndpoint<CreateAppointmentEndpoint>().RequirePermission(Permissions.Coordination.Write);
        group.MapEndpoint<BookAppointmentEndpoint>().RequirePermission(Permissions.Coordination.Write);
        group.MapEndpoint<CompleteAppointmentEndpoint>().RequirePermission(Permissions.Coordination.Write);
        group.MapEndpoint<CancelAppointmentEndpoint>().RequirePermission(Permissions.Coordination.Write);
        group.MapEndpoint<MarkNoShowAppointmentEndpoint>().RequirePermission(Permissions.Coordination.Write);
    }
}
