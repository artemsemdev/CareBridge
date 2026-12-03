using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Api.Endpoints;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Monitoring.Api.Features.Shared;
using Monitoring.Domain.Rules;

namespace Monitoring.Api.Features.ListObservationTypes;

/// <summary>
/// Maps <c>GET /api/v1/observation-types</c>: the observation catalog (code, display name, UCUM unit, plausible range)
/// with the threshold bands and trend criteria of the rules that evaluate each type. Reference data: the same for every
/// caller until the next deployment, not paged. The SPA draws the bands on its vitals charts (#74).
/// </summary>
internal sealed class ListObservationTypesEndpoint : IEndpoint
{
    private static readonly JsonSerializerOptions ExampleJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle)
            .WithName("ListObservationTypes")
            .WithSummary("List the observation types and their rules")
            .WithDescription(
                "Returns every observation type the context records: its LOINC code, display name, UCUM unit and plausible "
                + "range, and the rules that evaluate it: the threshold rule's normal range and severity bands, and the "
                + "trend rules' criteria. Every rule has a stable id and the version evaluated now.")
            .AddOpenApiOperationTransformer(Examples);

    private static Ok<ObservationTypeListResponse> Handle(RuleCatalog rules) => TypedResults.Ok(ObservationTypeListResponse.From(rules));

    /// <summary>The example is the shipped catalog itself, so it is always a true and valid instance of the schema.</summary>
    private static Task Examples(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var rules = context.ApplicationServices.GetRequiredService<RuleCatalog>();
        OpenApiExamples.SetResponseExample(operation, "200", OpenApiExamples.Json, JsonSerializer.Serialize(ObservationTypeListResponse.From(rules), ExampleJson));
        return Task.CompletedTask;
    }
}
