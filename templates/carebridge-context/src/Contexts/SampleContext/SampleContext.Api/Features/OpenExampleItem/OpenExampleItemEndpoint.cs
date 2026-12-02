using System.ComponentModel.DataAnnotations;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Idempotency;
using Microsoft.AspNetCore.Http.HttpResults;

namespace SampleContext.Api.Features.OpenExampleItem;

/// <summary>
/// The request body of <c>POST /api/v1/example-items</c>. Simple rules are DataAnnotations here; rules that need
/// more than one property, or I/O, live in <c>OpenExampleItemValidator.cs</c>.
/// </summary>
internal sealed partial record OpenExampleItemRequest([Required] string? Title);

/// <summary>The response body of <c>POST /api/v1/example-items</c>.</summary>
internal sealed record OpenExampleItemResponse(Guid Id, string Title, string Status, DateTimeOffset OpenedAt);

/// <summary>
/// Maps <c>POST /api/v1/example-items</c>. The built-in Minimal API validation rejects an invalid request with a
/// <c>400</c> validation problem before <see cref="Handle"/> runs; an <c>Idempotency-Key</c> header makes retries safe.
/// </summary>
internal sealed class OpenExampleItemEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/", Handle)
            .WithName("OpenExampleItem")
            .ProducesValidationProblem()
            .WithIdempotency();

    private static async Task<Created<OpenExampleItemResponse>> Handle(
        OpenExampleItemRequest request,
        OpenExampleItemHandler handler,
        CancellationToken cancellationToken)
    {
        var response = await handler.HandleAsync(request, cancellationToken);
        return TypedResults.Created($"/api/v1/example-items/{response.Id}", response);
    }
}
