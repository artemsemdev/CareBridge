using System.ComponentModel;
using System.Text.Json;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Validation;
using CareBridge.BuildingBlocks.Security;
using Coordination.Api.Features.Shared;
using Coordination.Domain.Appointments;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Coordination.Api.Features.TransitionAppointment;

/// <summary>
/// The four lifecycle commands, <c>POST /api/v1/appointments/{id}:book</c>, <c>:complete</c>, <c>:cancel</c> and
/// <c>:markNoShow</c> (AIP-136 custom methods, the verb in camelCase), mapped the same way: no body, the actor from the
/// token, the <c>If-Match</c> header required (<c>428</c> without it, <c>412</c> when stale), and a move the status does
/// not allow a <c>409</c>. Each publishes <c>appointment-status-changed</c> in the same transaction (outbox); <c>:book</c>
/// also <c>appointment-booked</c> and schedules the missed-appointment check, <c>:complete</c>
/// <c>appointment-completed</c>, and <c>:markNoShow</c> <c>appointment-missed</c> unless the check reported it already.
/// </summary>
internal static class AppointmentTransitions
{
    /// <summary>Maps one lifecycle command.</summary>
    /// <param name="group">The <c>/appointments</c> group.</param>
    /// <param name="action">The action.</param>
    /// <param name="summary">The operation's summary.</param>
    /// <param name="description">The operation's description.</param>
    /// <param name="examples">The operation's examples.</param>
    /// <returns>The endpoint.</returns>
    public static RouteHandlerBuilder Map(
        IEndpointRouteBuilder group,
        AppointmentAction action,
        string summary,
        string description,
        Func<OpenApiOperation, OpenApiOperationTransformerContext, CancellationToken, Task> examples) =>
        group.MapPost($"/{{id:guid}}:{MethodOf(action)}", (
                [Description("The appointment id.")][NotEmptyGuid] Guid id,
                AppointmentCommandRunner runner,
                ICurrentActor currentActor,
                HttpContext httpContext,
                CancellationToken cancellationToken) => HandleAsync(id, action, runner, currentActor, httpContext, cancellationToken))
            .WithName(action + "Appointment")
            .WithSummary(summary)
            .WithDescription(description)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireIfMatch()
            .AddOpenApiOperationTransformer(examples);

    /// <summary>The custom method of an action: its name in camelCase (<c>book</c>, <c>markNoShow</c>).</summary>
    /// <param name="action">The action.</param>
    /// <returns>The custom method.</returns>
    public static string MethodOf(AppointmentAction action) => JsonNamingPolicy.CamelCase.ConvertName(action.ToString());

    private static async Task<Results<Ok<AppointmentResponse>, ProblemHttpResult>> HandleAsync(
        Guid id,
        AppointmentAction action,
        AppointmentCommandRunner runner,
        ICurrentActor currentActor,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var actor = currentActor.GetRequiredActor().Subject;
        var result = await runner.RunAsync(id, action, actor, httpContext.Request.CheckIfMatch, cancellationToken);
        return AppointmentCommandResponses.ToHttp(result, id, httpContext.Response);
    }
}

/// <summary>Maps <c>POST /api/v1/appointments/{id}:book</c>: Proposed → Booked, while the start is still ahead.</summary>
internal sealed class BookAppointmentEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) => AppointmentTransitions.Map(
        group,
        AppointmentAction.Book,
        "Book an appointment",
        "Confirms a proposed appointment for its time, recording the caller and the time, and schedules its "
        + "missed-appointment check for its start plus the grace period (missedAfter). An appointment whose start has "
        + "passed is a 409 (rule appointment.start-in-the-past). Requires If-Match with the appointment's ETag: 428 without "
        + "it, 412 when the appointment changed since it was read. Any other status is a 409.",
        AppointmentApiExamples.BookAppointment);
}

/// <summary>Maps <c>POST /api/v1/appointments/{id}:complete</c>: Booked → Completed.</summary>
internal sealed class CompleteAppointmentEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) => AppointmentTransitions.Map(
        group,
        AppointmentAction.Complete,
        "Complete an appointment",
        "Records that a booked appointment took place, with the caller and the time, also after it was reported missed. "
        + "Completing an appointment for a milestone reports the milestone to care management. Requires If-Match with the "
        + "appointment's ETag: 428 without it, 412 when the appointment changed. Any other status is a 409.",
        AppointmentApiExamples.CompleteAppointment);
}

/// <summary>Maps <c>POST /api/v1/appointments/{id}:cancel</c>: Proposed or Booked → Canceled.</summary>
internal sealed class CancelAppointmentEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) => AppointmentTransitions.Map(
        group,
        AppointmentAction.Cancel,
        "Cancel an appointment",
        "Calls off a proposed or booked appointment, recording the caller and the time. Completed, canceled and no-show "
        + "appointments are a 409. Requires If-Match with the appointment's ETag: 428 without it, 412 when the appointment "
        + "changed since it was read.",
        AppointmentApiExamples.CancelAppointment);
}

/// <summary>Maps <c>POST /api/v1/appointments/{id}:markNoShow</c>: Booked → NoShow.</summary>
internal sealed class MarkNoShowAppointmentEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) => AppointmentTransitions.Map(
        group,
        AppointmentAction.MarkNoShow,
        "Mark an appointment a no-show",
        "Records that the patient did not attend a booked appointment, with the caller and the time; it is then missed "
        + "(reason noShow) unless the missed-appointment check reported it already. Requires If-Match with the "
        + "appointment's ETag: 428 without it, 412 when the appointment changed. Any other status is a 409.",
        AppointmentApiExamples.MarkNoShowAppointment);
}
