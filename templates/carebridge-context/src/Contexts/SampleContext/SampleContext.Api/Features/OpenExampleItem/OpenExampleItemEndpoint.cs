using Microsoft.AspNetCore.Http.HttpResults;

namespace SampleContext.Api.Features.OpenExampleItem;

/// <summary>The request body of <c>POST /api/v1/example-items</c>.</summary>
internal sealed record OpenExampleItemRequest(string? Title);

/// <summary>The response body of <c>POST /api/v1/example-items</c>.</summary>
internal sealed record OpenExampleItemResponse(Guid Id, string Title, string Status, DateTimeOffset OpenedAt);

/// <summary>Maps <c>POST /api/v1/example-items</c>: validates the request, then delegates to the handler.</summary>
internal static class OpenExampleItemEndpoint
{
    public static RouteHandlerBuilder MapOpenExampleItem(this IEndpointRouteBuilder group) =>
        group.MapPost("/", Handle).WithName("OpenExampleItem");

    private static Results<Created<OpenExampleItemResponse>, ValidationProblem> Handle(
        OpenExampleItemRequest request,
        OpenExampleItemHandler handler)
    {
        var errors = OpenExampleItemValidator.Validate(request);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var response = handler.Handle(request);
        return TypedResults.Created($"/api/v1/example-items/{response.Id}", response);
    }
}
