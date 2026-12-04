using System.ComponentModel;
using Audit.Api.Features.Shared;
using Audit.Api.Infrastructure.Persistence;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Api.Validation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Audit.Api.Features.GetAuditRecord;

/// <summary>Maps <c>GET /api/v1/audit-records/{id}</c>: one audit record with its payload and its links in the chain.</summary>
internal sealed class GetAuditRecordEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/{id:guid}", Handle)
            .WithName("GetAuditRecord")
            .WithSummary("Get an audit record")
            .WithDescription(
                "Returns one audit record with the event's payload, its sequence number, the previous record's hash and its "
                + "own hash, so a reader can check a link of the chain by hand.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .AddOpenApiOperationTransformer(AuditApiExamples.GetAuditRecord);

    private static async Task<Results<Ok<AuditRecordResponse>, ProblemHttpResult>> Handle(
        [Description("The audit record id.")][NotEmptyGuid] Guid id,
        AuditDbContext db,
        CancellationToken cancellationToken)
    {
        var record = await db.AuditRecords.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        return record is null
            ? ApiProblems.NotFound(NotFound(id))
            : TypedResults.Ok(AuditRecordResponse.From(record));
    }

    /// <summary>The detail of the <c>404</c>.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The detail.</returns>
    public static string NotFound(Guid id) => $"Audit record {id} was not found.";
}
