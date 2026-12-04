using System.Text.Json;
using System.Text.Json.Serialization;
using Audit.Api.Features.ExportAuditRecords;
using Audit.Api.Features.GetAuditRecord;
using Audit.Api.Features.ListAuditRecords;
using Audit.Api.Features.VerifyAuditChain;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Security;

namespace Audit.Api.Features;

/// <summary>
/// The single place where the context's vertical slices are registered. Each feature folder under Features/ holds its
/// endpoint and handler; add its handler to <see cref="AddFeatures"/> and its endpoint to the resource's endpoint group.
/// </summary>
internal static class FeatureRegistration
{
    public static IServiceCollection AddFeatures(this IServiceCollection services)
    {
        // Enums travel as camelCase names, never as numbers: the OpenAPI document lists the names.
        services.ConfigureHttpJsonOptions(json =>
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false)));

        // The list's keyset reader. The consumer of every integration event (RecordEvents) is infrastructure: its
        // appender is registered with the messaging in AddInfrastructure.
        services.AddScoped<ListAuditRecordsHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapFeatures(this IEndpointRouteBuilder app)
    {
        // /api/v1, OpenAPI document "v1". A breaking change gets a new MapApiVersion(2) group and
        // AddCareBridgeOpenApiDocument("v2"); v1 keeps working until its clients have moved.
        var v1 = app.MapApiVersion(1);
        v1.MapEndpointGroup<AuditRecordsEndpointGroup>();
        v1.MapEndpointGroup<AuditRecordsVerifyEndpointGroup>();
        v1.MapEndpointGroup<AuditRecordsExportEndpointGroup>();
        return app;
    }
}

/// <summary>
/// The <c>/api/v1/audit-records</c> resource: the tamper-evident audit log, read-only. Reading it requires
/// <c>audit.read</c> (ADR-018 §4: Omar and Ava).
/// </summary>
internal sealed class AuditRecordsEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/audit-records";

    public static string Tag => "AuditRecords";

    public static void MapEndpoints(RouteGroupBuilder group)
    {
        // Every endpoint requires exactly one permission (ADR-018 §3 and §4), declared here, next to its route, and has a
        // row in tests/Audit.Api.Tests/Security/AuthorizationMatrixTests.cs.
        group.MapEndpoint<ListAuditRecordsEndpoint>().RequirePermission(Permissions.Audit.Read);
        group.MapEndpoint<GetAuditRecordEndpoint>().RequirePermission(Permissions.Audit.Read);
    }
}

/// <summary><c>GET /api/v1/audit-records:verify</c>, a read-only custom method on the collection (AIP-136): <c>audit.verify</c>, Ava only.</summary>
internal sealed class AuditRecordsVerifyEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/audit-records:verify";

    public static string Tag => "AuditRecords";

    public static void MapEndpoints(RouteGroupBuilder group) =>
        group.MapEndpoint<VerifyAuditChainEndpoint>().RequirePermission(Permissions.Audit.Verify);
}

/// <summary><c>GET /api/v1/audit-records:export</c>, a read-only custom method on the collection (AIP-136): <c>audit.export</c>, Ava only.</summary>
internal sealed class AuditRecordsExportEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/audit-records:export";

    public static string Tag => "AuditRecords";

    public static void MapEndpoints(RouteGroupBuilder group) =>
        group.MapEndpoint<ExportAuditRecordsEndpoint>().RequirePermission(Permissions.Audit.Export);
}
