using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Fhir;
using Monitoring.Api.Features.GetObservation;
using Monitoring.Api.Features.ListCaseObservations;
using FhirResource = Hl7.Fhir.Model.Resource;

namespace Monitoring.Api.Features.FhirExport;

/// <summary>
/// The Observation export (#115): <c>GET /fhir/r4/Observation/{id}</c> and
/// <c>GET /fhir/r4/Observation?patient:identifier=...</c>, a case's readings, newest effective time first. Both run the
/// REST API's own reads (<see cref="GetObservationHandler"/>, and <see cref="ListCaseObservationsHandler"/> without a
/// filter, with its keyset pagination) and map their <see cref="Shared.ObservationResponse"/>
/// (<see cref="ObservationFhirMapper"/>), so the export shows what <c>GET /api/v1/cases/{caseId}/observations</c> shows to
/// the same caller under the same permission, observations.read.
/// </summary>
/// <param name="get">The read of one reading.</param>
/// <param name="list">The case's readings.</param>
internal sealed class ObservationFhirSource(GetObservationHandler get, ListCaseObservationsHandler list) : IFhirExportSource
{
    /// <inheritdoc />
    public static FhirExportResource Resource => FhirExports.Observation;

    /// <inheritdoc />
    public async Task<FhirResource?> ReadAsync(Guid id, CancellationToken cancellationToken) =>
        await get.HandleAsync(id, cancellationToken) is { } observation ? ObservationFhirMapper.Map(observation) : null;

    /// <inheritdoc />
    public async Task<PagedResponse<FhirResource>> SearchAsync(Guid caseId, string? cursor, int? pageSize, CancellationToken cancellationToken)
    {
        var page = await list.HandleAsync(new CaseObservationFilter(caseId, [], null, null), cursor, pageSize, cancellationToken);
        return new PagedResponse<FhirResource>([.. page.Items.Select(ObservationFhirMapper.Map)], page.NextCursor, page.HasMore);
    }
}
