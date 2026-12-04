using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Errors;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Coordination.Api.Features.Shared;

/// <summary>
/// Maps an <see cref="AppointmentCommandResult"/> to the response of an appointment command: <c>200</c> with the
/// appointment and its new <c>ETag</c>, <c>404</c>, <c>428</c>, <c>412</c> with the current <c>ETag</c>, or the domain's
/// <c>409</c>.
/// </summary>
internal static class AppointmentCommandResponses
{
    /// <summary>The detail of a <c>428</c>.</summary>
    public const string PreconditionRequiredDetail = "Changing an appointment needs an If-Match header with the appointment's ETag.";

    /// <summary>Maps a result.</summary>
    /// <param name="result">The result.</param>
    /// <param name="id">The appointment id.</param>
    /// <param name="response">The response, for the <c>ETag</c> header.</param>
    /// <returns>The HTTP result.</returns>
    public static Results<Ok<AppointmentResponse>, ProblemHttpResult> ToHttp(AppointmentCommandResult result, Guid id, HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        switch (result)
        {
            case AppointmentCommandResult.Changed changed:
                response.SetEntityTag(changed.Appointment.Etag);
                return TypedResults.Ok(changed.Appointment);
            case AppointmentCommandResult.NotFound:
                return ApiProblems.NotFound(NotFoundDetail(id));
            case AppointmentCommandResult.PreconditionRequired:
                return ApiProblems.PreconditionRequired(PreconditionRequiredDetail);
            case AppointmentCommandResult.Stale stale:
                response.SetEntityTag(stale.CurrentEntityTag);
                return ApiProblems.PreconditionFailed(StaleDetail(id));
            case AppointmentCommandResult.Refused refused:
                return DomainProblems.ToProblem(refused.Error);
            default:
                throw new InvalidOperationException($"Unexpected appointment command result {result.GetType().Name}.");
        }
    }

    /// <summary>The detail of a <c>404</c>.</summary>
    /// <param name="id">The appointment id.</param>
    /// <returns>The detail.</returns>
    public static string NotFoundDetail(Guid id) => $"Appointment {id} does not exist.";

    /// <summary>The detail of a <c>412</c>.</summary>
    /// <param name="id">The appointment id.</param>
    /// <returns>The detail.</returns>
    public static string StaleDetail(Guid id) =>
        $"Appointment {id} changed since the If-Match version was read. Read it again and repeat the change if it still applies.";
}
