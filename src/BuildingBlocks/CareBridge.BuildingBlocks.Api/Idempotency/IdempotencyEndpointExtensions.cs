using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace CareBridge.BuildingBlocks.Api.Idempotency;

/// <summary>Adds <c>Idempotency-Key</c> handling to an endpoint.</summary>
public static class IdempotencyEndpointExtensions
{
    /// <summary>
    /// Makes a <c>POST</c> endpoint idempotent per the IETF <c>Idempotency-Key</c> header draft:
    /// <list type="bullet">
    ///   <item>The first request with a key runs and its status, headers and body are stored.</item>
    ///   <item>A repeat with the same key and the same request replays the stored response without running the endpoint
    ///   (binding, validation or handler) again, and adds <c>Idempotent-Replayed: true</c>.</item>
    ///   <item>The same key with a different request returns <c>422</c> ProblemDetails.</item>
    ///   <item>A repeat while the first request is still running returns <c>409</c> ProblemDetails.</item>
    ///   <item>A <c>5xx</c> response or an exception frees the key so the client can retry.</item>
    /// </list>
    /// The work is done by the middleware added with
    /// <see cref="ApiHostingExtensions.UseCareBridgeIdempotency"/>; this method marks the endpoint and adds a guard filter
    /// that fails loudly when that middleware is missing.
    /// </summary>
    /// <param name="builder">The endpoint.</param>
    /// <param name="required">
    /// When <see langword="true"/>, a request without the header gets <c>400</c> ProblemDetails; otherwise it runs
    /// without idempotency.
    /// </param>
    /// <returns>The endpoint builder.</returns>
    public static RouteHandlerBuilder WithIdempotency(this RouteHandlerBuilder builder, bool required = false)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .WithMetadata(new IdempotencyMetadata(required))
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .AddEndpointFilter(static (context, next) =>
                context.HttpContext.Items.ContainsKey(IdempotencyMiddleware.HandledMarker)
                    ? next(context)
                    : throw new InvalidOperationException(
                        "The endpoint uses WithIdempotency(), but the idempotency middleware did not run. "
                        + "Call app.UseCareBridgeIdempotency() after authentication and authorization and before mapping endpoints."));
    }
}

/// <summary>Endpoint metadata that marks an endpoint as honoring <c>Idempotency-Key</c>.</summary>
/// <param name="Required">Whether the header is required.</param>
public sealed record IdempotencyMetadata(bool Required)
{
    /// <summary>The request header name.</summary>
    public const string HeaderName = "Idempotency-Key";

    /// <summary>The response header added to a replayed response.</summary>
    public const string ReplayedHeaderName = "Idempotent-Replayed";
}
