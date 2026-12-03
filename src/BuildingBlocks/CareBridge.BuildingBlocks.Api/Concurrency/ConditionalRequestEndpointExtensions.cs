using CareBridge.BuildingBlocks.Api.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace CareBridge.BuildingBlocks.Api.Concurrency;

/// <summary>Declares the entity-tag behavior of an endpoint: the responses it tags and the <c>If-Match</c> it requires.</summary>
public static class ConditionalRequestEndpointExtensions
{
    /// <summary>
    /// Marks an endpoint whose successful responses carry an <c>ETag</c> header. The endpoint sets it itself
    /// (<see cref="EntityTags.SetEntityTag"/>); the metadata documents the header in OpenAPI.
    /// </summary>
    /// <param name="builder">The endpoint.</param>
    /// <returns>The endpoint builder.</returns>
    public static RouteHandlerBuilder WithEntityTag(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(EntityTagMetadata.Instance);
    }

    /// <summary>
    /// Requires an <c>If-Match</c> header on an endpoint that changes a resource (optimistic concurrency, RFC 6585 and
    /// RFC 9110): a request without one gets a <c>428 Precondition Required</c> problem before the handler runs. The
    /// handler compares the header with the current entity tag (<see cref="EntityTags.CheckIfMatch"/>) and answers
    /// <c>412 Precondition Failed</c> (<see cref="ApiProblems.PreconditionFailed"/>) when it is stale. The metadata adds
    /// the required header and both responses to the OpenAPI document. Responses of the endpoint also carry the new
    /// <c>ETag</c> (<see cref="WithEntityTag"/>).
    /// </summary>
    /// <param name="builder">The endpoint.</param>
    /// <returns>The endpoint builder.</returns>
    public static RouteHandlerBuilder RequireIfMatch(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .WithMetadata(IfMatchMetadata.Instance)
            .WithMetadata(EntityTagMetadata.Instance)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .AddEndpointFilter(static async (context, next) =>
                context.HttpContext.Request.Headers.IfMatch.Any(value => !string.IsNullOrWhiteSpace(value))
                    ? await next(context)
                    : ApiProblems.PreconditionRequired(
                        $"This request changes the resource, so it needs an {HeaderNames.IfMatch} header with the resource's "
                        + $"current {HeaderNames.ETag}. Read the resource first."));
    }
}

/// <summary>Endpoint metadata: the endpoint's successful responses carry an <c>ETag</c> header.</summary>
public sealed class EntityTagMetadata
{
    private EntityTagMetadata()
    {
    }

    /// <summary>Gets the single instance.</summary>
    public static EntityTagMetadata Instance { get; } = new();
}

/// <summary>Endpoint metadata: the endpoint requires an <c>If-Match</c> header.</summary>
public sealed class IfMatchMetadata
{
    private IfMatchMetadata()
    {
    }

    /// <summary>Gets the single instance.</summary>
    public static IfMatchMetadata Instance { get; } = new();
}
