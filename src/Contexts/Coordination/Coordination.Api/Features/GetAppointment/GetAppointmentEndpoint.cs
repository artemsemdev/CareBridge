using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Api.Validation;
using Coordination.Api.Features.Shared;
using Coordination.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Coordination.Api.Features.GetAppointment;

/// <summary>
/// Maps <c>GET /api/v1/appointments/{id}</c>: one appointment, with its version as the <c>ETag</c> header (and the
/// <c>etag</c> field), which every command on the appointment requires in <c>If-Match</c>. A missing appointment is a
/// <c>404</c>.
/// </summary>
internal sealed class GetAppointmentEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/{id:guid}", Handle)
            .WithName("GetAppointment")
            .WithSummary("Get an appointment")
            .WithDescription(
                "Returns one appointment. The ETag header (also the etag field) is the appointment's version: send it in "
                + "If-Match to book, complete, cancel or mark the appointment a no-show.")
            .WithEntityTag()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .AddOpenApiOperationTransformer(AppointmentApiExamples.GetAppointment);

    private static async Task<Results<Ok<AppointmentResponse>, ProblemHttpResult>> Handle(
        [Description("The appointment id.")][NotEmptyGuid] Guid id,
        GetAppointmentHandler handler,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        if (await handler.HandleAsync(id, cancellationToken) is not { } found)
        {
            return ApiProblems.NotFound(AppointmentCommandResponses.NotFoundDetail(id));
        }

        response.SetEntityTag(found.Etag);
        return TypedResults.Ok(found);
    }
}

/// <summary>Loads an appointment with its version, or returns <see langword="null"/> when it does not exist.</summary>
/// <param name="db">The context.</param>
/// <param name="clock">The clock: what overdue means now.</param>
internal sealed class GetAppointmentHandler(CoordinationDbContext db, TimeProvider clock)
{
    public async Task<AppointmentResponse?> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        // Tracked, not AsNoTracking: the version (xmin) is a shadow property, read from the entry.
        var appointment = await db.Appointments.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        return appointment is null ? null : AppointmentResponse.From(appointment, db.VersionOf(appointment), clock.GetUtcNow());
    }
}
