using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace CareBridge.BuildingBlocks.Api.Endpoints;

/// <summary>
/// One vertical slice's HTTP endpoint (<c>Features/&lt;Feature&gt;/&lt;Feature&gt;Endpoint.cs</c>). The slice maps exactly
/// one route on the group it belongs to and returns the builder, so the group or the slice can add metadata such as
/// <c>RequireAuthorization(Permissions.Cases.Write)</c> (ADR-018: every endpoint declares exactly one permission policy).
/// </summary>
/// <example>
/// <code>
/// internal sealed class OpenCaseEndpoint : IEndpoint
/// {
///     public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
///         group.MapPost("/", Handle).WithName("OpenCase").WithIdempotency();
/// }
/// </code>
/// </example>
public interface IEndpoint
{
    /// <summary>Maps the endpoint on <paramref name="group"/>.</summary>
    /// <param name="group">The endpoint group (for example <c>/api/v1/cases</c>).</param>
    /// <returns>The route handler builder of the mapped endpoint.</returns>
    static abstract RouteHandlerBuilder Map(IEndpointRouteBuilder group);
}
