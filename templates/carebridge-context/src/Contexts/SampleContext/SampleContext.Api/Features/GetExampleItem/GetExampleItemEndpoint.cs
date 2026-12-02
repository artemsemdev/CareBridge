using Microsoft.AspNetCore.Http.HttpResults;

namespace SampleContext.Api.Features.GetExampleItem;

/// <summary>The response body of <c>GET /api/v1/example-items/{id}</c>.</summary>
internal sealed record GetExampleItemResponse(
    Guid Id,
    string Title,
    string Status,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ClosedAt);

/// <summary>Maps <c>GET /api/v1/example-items/{id}</c>: validates the route values, then delegates to the handler.</summary>
internal static class GetExampleItemEndpoint
{
    public static RouteHandlerBuilder MapGetExampleItem(this IEndpointRouteBuilder group) =>
        group.MapGet("/{id:guid}", Handle).WithName("GetExampleItem");

    private static Results<Ok<GetExampleItemResponse>, NotFound, ValidationProblem> Handle(
        Guid id,
        GetExampleItemHandler handler)
    {
        var errors = GetExampleItemValidator.Validate(id);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var response = handler.Handle(id);
        return response is null ? TypedResults.NotFound() : TypedResults.Ok(response);
    }
}
