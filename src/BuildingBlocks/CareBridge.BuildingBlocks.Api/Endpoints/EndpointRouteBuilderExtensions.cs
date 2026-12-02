using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace CareBridge.BuildingBlocks.Api.Endpoints;

/// <summary>Route-group conventions: <c>/api/v{n}</c> version groups, resource groups and vertical-slice endpoints.</summary>
public static class EndpointRouteBuilderExtensions
{
    /// <summary>
    /// Creates the <c>/api/v{majorVersion}</c> route group. Its endpoints belong to the OpenAPI document named
    /// <c>v{majorVersion}</c> (see <see cref="ApiHostingExtensions.AddCareBridgeOpenApiDocument"/>).
    /// </summary>
    /// <param name="endpoints">The application's endpoint route builder.</param>
    /// <param name="majorVersion">The major API version, 1 or higher.</param>
    /// <returns>The version group.</returns>
    public static RouteGroupBuilder MapApiVersion(this IEndpointRouteBuilder endpoints, int majorVersion = 1)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentOutOfRangeException.ThrowIfLessThan(majorVersion, 1);

        var documentName = ApiVersioning.DocumentName(majorVersion);
        return endpoints
            .MapGroup(string.Create(CultureInfo.InvariantCulture, $"/api/{documentName}"))
            .WithGroupName(documentName);
    }

    /// <summary>
    /// Maps <typeparamref name="TGroup"/> under <paramref name="versionGroup"/>: creates the route group for
    /// <see cref="IEndpointGroup.RoutePrefix"/>, tags it with <see cref="IEndpointGroup.Tag"/>, declares the default
    /// <c>500</c> ProblemDetails response and then lets the group map its endpoints.
    /// </summary>
    /// <typeparam name="TGroup">The endpoint group.</typeparam>
    /// <param name="versionGroup">The version group from <see cref="MapApiVersion"/>.</param>
    /// <returns>The resource group.</returns>
    public static RouteGroupBuilder MapEndpointGroup<TGroup>(this IEndpointRouteBuilder versionGroup)
        where TGroup : IEndpointGroup
    {
        ArgumentNullException.ThrowIfNull(versionGroup);

        var group = versionGroup
            .MapGroup(TGroup.RoutePrefix)
            .WithTags(TGroup.Tag)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        TGroup.MapEndpoints(group);
        return group;
    }

    /// <summary>Maps one vertical-slice endpoint on <paramref name="group"/>.</summary>
    /// <typeparam name="TEndpoint">The slice's endpoint.</typeparam>
    /// <param name="group">The resource group.</param>
    /// <returns>The route handler builder of the mapped endpoint.</returns>
    public static RouteHandlerBuilder MapEndpoint<TEndpoint>(this IEndpointRouteBuilder group)
        where TEndpoint : IEndpoint
    {
        ArgumentNullException.ThrowIfNull(group);
        return TEndpoint.Map(group);
    }
}

/// <summary>Helpers for URL-segment API versions.</summary>
public static class ApiVersioning
{
    /// <summary>Gets the OpenAPI document name and URL segment for a major version, for example <c>v1</c>.</summary>
    /// <param name="majorVersion">The major API version.</param>
    /// <returns>The document name.</returns>
    public static string DocumentName(int majorVersion) =>
        string.Create(CultureInfo.InvariantCulture, $"v{majorVersion}");
}
