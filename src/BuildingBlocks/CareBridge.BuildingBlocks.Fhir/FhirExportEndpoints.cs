using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Security;
using Hl7.Fhir.Model;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using IssueType = Hl7.Fhir.Model.OperationOutcome.IssueType;

namespace CareBridge.BuildingBlocks.Fhir;

/// <summary>
/// What a context implements to export one resource type (#115): read one resource by its id, and read one page of a
/// case's resources. Both map the context's own REST representation, so the export shows a caller nothing that the REST
/// API's reads of the same data, under the same permission, do not.
/// </summary>
public interface IFhirExportSource
{
    /// <summary>Gets the exported type, from <see cref="FhirExports"/>.</summary>
    static abstract FhirExportResource Resource { get; }

    /// <summary>Reads one resource.</summary>
    /// <param name="id">The CareBridge id.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The resource, or <see langword="null"/> when there is none with this id.</returns>
    Task<Resource?> ReadAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Reads one page of a case's resources with the REST API's keyset pagination
    /// (<see cref="CursorPaginator.ParseRequest{TKey}"/>, which throws <see cref="InvalidPageRequestException"/> for a page
    /// size out of range or a cursor of another search).
    /// </summary>
    /// <param name="caseId">The case.</param>
    /// <param name="cursor">The cursor of the next page, or <see langword="null"/> for the first.</param>
    /// <param name="pageSize">The page size, or <see langword="null"/> for the default.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The page.</returns>
    Task<PagedResponse<Resource>> SearchAsync(Guid caseId, string? cursor, int? pageSize, CancellationToken cancellationToken);
}

/// <summary>Maps the read and the search of an exported type (#115).</summary>
public static class FhirExportEndpoints
{
    /// <summary>
    /// Maps <c>GET [base]/{Type}/{id}</c> (read) and <c>GET [base]/{Type}</c> (search by patient, <see cref="FhirSearch"/>)
    /// on the facade's group (<see cref="FhirHostingExtensions.MapCareBridgeFhir"/>), each requiring the type's one
    /// permission (ADR-018 §3 and §4). A read of an id that is not a CareBridge id, or of a resource that does not exist, is
    /// a <c>404</c>; a search the facade does not support is a <c>400</c>; both are <c>OperationOutcome</c> resources.
    /// Register <typeparamref name="TSource"/> as a scoped service.
    /// </summary>
    /// <typeparam name="TSource">The context's source of the type.</typeparam>
    /// <param name="fhir">The facade's group.</param>
    /// <returns>The same group.</returns>
    public static IEndpointRouteBuilder MapFhirExport<TSource>(this IEndpointRouteBuilder fhir)
        where TSource : class, IFhirExportSource
    {
        ArgumentNullException.ThrowIfNull(fhir);

        var resource = TSource.Resource;
        fhir.MapGet($"/{resource.Type}/{{id}}", ReadAsync<TSource>)
            .WithName($"Fhir{resource.Type}Read")
            .RequirePermission(resource.Permission);
        fhir.MapGet($"/{resource.Type}", SearchAsync<TSource>)
            .WithName($"Fhir{resource.Type}Search")
            .RequirePermission(resource.Permission);
        return fhir;
    }

    private static async Task<IResult> ReadAsync<TSource>(string id, [FromServices] TSource source, CancellationToken cancellationToken)
        where TSource : class, IFhirExportSource
    {
        var type = TSource.Resource.Type;
        if (!FhirIds.TryParse(id, out var guid) || await source.ReadAsync(guid, cancellationToken) is not { } found)
        {
            // The id is not repeated: it is whatever the client put in the URL.
            return FhirResults.Outcome(StatusCodes.Status404NotFound, IssueType.NotFound, $"There is no {type} with this id.");
        }

        return FhirResults.Resource(found);
    }

    private static async Task<IResult> SearchAsync<TSource>(
        HttpRequest request,
        [FromServices] TSource source,
        [FromServices] TimeProvider clock,
        CancellationToken cancellationToken)
        where TSource : class, IFhirExportSource
    {
        var parsed = FhirSearch.Parse(request.Query);
        if (parsed.Search is not { } search)
        {
            return FhirResults.Outcome(StatusCodes.Status400BadRequest, parsed.Issues);
        }

        var (page, issue) = await FhirSearch.RunAsync(
            search,
            (caseId, cursor, pageSize) => source.SearchAsync(caseId, cursor, pageSize, cancellationToken));
        return page is null
            ? FhirResults.Outcome(StatusCodes.Status400BadRequest, [issue!])
            : FhirResults.Resource(FhirSearch.Searchset(TSource.Resource.Type, search, page, clock.GetUtcNow()));
    }
}
