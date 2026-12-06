using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Fhir;
using Coordination.Api.Features.GetTask;
using Coordination.Api.Features.ListTasks;
using FhirResource = Hl7.Fhir.Model.Resource;

namespace Coordination.Api.Features.FhirExport;

/// <summary>
/// The Task export (#115): <c>GET /fhir/r4/Task/{id}</c> and <c>GET /fhir/r4/Task?patient:identifier=...</c>, a case's
/// tasks in work-queue order. Both run the REST API's own reads (<see cref="GetTaskHandler"/>, and
/// <see cref="ListTasksHandler"/> filtered to the case, with its keyset pagination) and map their
/// <see cref="Shared.TaskResponse"/> (<see cref="TaskFhirMapper"/>), so the export shows what <c>GET /api/v1/tasks</c>
/// shows to the same caller under the same permission, coordination.read.
/// </summary>
/// <param name="get">The read of one task.</param>
/// <param name="list">The work-queue list.</param>
internal sealed class TaskFhirSource(GetTaskHandler get, ListTasksHandler list) : IFhirExportSource
{
    /// <inheritdoc />
    public static FhirExportResource Resource => FhirExports.Task;

    /// <inheritdoc />
    public async Task<FhirResource?> ReadAsync(Guid id, CancellationToken cancellationToken) =>
        await get.HandleAsync(id, cancellationToken) is { } task ? TaskFhirMapper.Map(task) : null;

    /// <inheritdoc />
    public async Task<PagedResponse<FhirResource>> SearchAsync(Guid caseId, string? cursor, int? pageSize, CancellationToken cancellationToken)
    {
        var filter = new TaskListFilter(null, null, [], [], [], caseId, null, null);
        var page = await list.HandleAsync(filter, cursor, pageSize, cancellationToken);
        return new PagedResponse<FhirResource>([.. page.Items.Select(TaskFhirMapper.Map)], page.NextCursor, page.HasMore);
    }
}
