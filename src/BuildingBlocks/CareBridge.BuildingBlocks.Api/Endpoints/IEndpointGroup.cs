using Microsoft.AspNetCore.Routing;

namespace CareBridge.BuildingBlocks.Api.Endpoints;

/// <summary>
/// A resource's set of endpoints under one route prefix and one OpenAPI tag, for example every slice under
/// <c>/api/v1/cases</c>. <see cref="EndpointRouteBuilderExtensions.MapEndpointGroup{TGroup}"/> creates the route group,
/// applies the shared conventions (tag, default ProblemDetails responses) and then calls <see cref="MapEndpoints"/>.
/// </summary>
/// <remarks>
/// Authorization (ADR-018, #50) is added in <see cref="MapEndpoints"/>, either for the whole group
/// (<c>group.RequireAuthorization(...)</c>) or per slice on the builder returned by <see cref="IEndpoint.Map"/>.
/// </remarks>
public interface IEndpointGroup
{
    /// <summary>Gets the route prefix below the version group, for example <c>/cases</c>.</summary>
    static abstract string RoutePrefix { get; }

    /// <summary>Gets the OpenAPI tag shared by the group's endpoints, for example <c>Cases</c>.</summary>
    static abstract string Tag { get; }

    /// <summary>Maps the group's endpoints, usually one <c>group.MapEndpoint&lt;TEndpoint&gt;()</c> line per slice.</summary>
    /// <param name="group">The route group created for <see cref="RoutePrefix"/>.</param>
    static abstract void MapEndpoints(RouteGroupBuilder group);
}
