using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Idempotency;
using CareBridge.BuildingBlocks.Messaging;
using Coordination.Api.Features.Shared;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Api.Infrastructure.Telemetry;
using Coordination.Domain.Appointments;
using Coordination.Domain.Common;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Coordination.Api.Features.CreateAppointment;

/// <summary>
/// The request body of <c>POST /api/v1/appointments</c>. The case, type and start are required; the formats and ranges are
/// the domain's (<see cref="Appointment.Propose"/>), checked in <see cref="Validate"/> and, for the start, which needs the
/// current time, by the handler.
/// </summary>
/// <param name="CaseId">The case.</param>
/// <param name="Type">What kind of appointment it is.</param>
/// <param name="ScheduledAt">When it starts.</param>
/// <param name="DurationMinutes">How long it takes.</param>
/// <param name="Location">Where it takes place.</param>
/// <param name="MilestoneId">The care-plan milestone it fulfils.</param>
internal sealed record CreateAppointmentRequest(
    [property: Description("The case the appointment belongs to.")]
    [Required]
    Guid? CaseId,
    [property: Description("What kind of appointment it is: followUp, labWork or specialist.")]
    [Required]
    AppointmentType? Type,
    [property: Description("When it starts (RFC 3339), in the future and at most 365 days ahead.")]
    [Required]
    DateTimeOffset? ScheduledAt,
    [property: Description("How long it takes, 5 to 480 minutes. Default 30.")]
    int? DurationMinutes,
    [property: Description("Where it takes place, for example a clinic and room; at most 200 characters after trimming. Keep clinical detail out of it. Stored in coordination, never published in an event.")]
    string? Location,
    [property: Description("The care-plan milestone the appointment fulfils, if any: completing the appointment reports it to care management.")]
    Guid? MilestoneId) : IValidatableObject
{
    /// <summary>Checks the fields with the domain's rules, so the API and the domain cannot disagree.</summary>
    /// <param name="validationContext">The validation context.</param>
    /// <returns>The problems.</returns>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (CaseId == Guid.Empty)
        {
            yield return new ValidationResult("The caseId must not be the empty GUID.", [nameof(CaseId)]);
        }

        if (Appointment.ValidateDuration(DurationMinutes) is { } duration)
        {
            yield return new ValidationResult(duration.Problem, [nameof(DurationMinutes)]);
        }

        if (Appointment.ValidateLocation(Location) is { } location)
        {
            yield return new ValidationResult(location.Problem, [nameof(Location)]);
        }

        if (MilestoneId == Guid.Empty)
        {
            yield return new ValidationResult("The milestoneId must not be the empty GUID.", [nameof(MilestoneId)]);
        }
    }
}

/// <summary>
/// Maps <c>POST /api/v1/appointments</c>: a coordinator proposes an appointment for a case (PRD FR-6). It is Proposed until
/// it is booked (<c>:book</c>). Returns <c>201</c> with <c>Location</c>, <c>ETag</c> and the appointment. A proposal
/// publishes nothing. The <c>Idempotency-Key</c> header is required: a retry replays the first response instead of
/// creating a second appointment.
/// </summary>
internal sealed class CreateAppointmentEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/", Handle)
            .WithName("CreateAppointment")
            .WithSummary("Propose an appointment")
            .WithDescription(
                "Creates a proposed appointment for a case: a follow-up visit, lab work or a specialist visit at a future "
                + "time, optionally for a care-plan milestone. Book it once the time is confirmed. Requires an "
                + "Idempotency-Key so that a retry does not create a second appointment.")
            .ProducesValidationProblem()
            .WithIdempotency(required: true)
            .WithEntityTag()
            .AddOpenApiOperationTransformer(AppointmentApiExamples.CreateAppointment);

    private static async Task<Results<Created<AppointmentResponse>, ProblemHttpResult>> Handle(
        CreateAppointmentRequest request,
        CreateAppointmentHandler handler,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request, cancellationToken);
        if (result.Value is not AppointmentResponse created)
        {
            return DomainProblems.ToProblem(result.Error!);
        }

        response.SetEntityTag(created.Etag);
        return TypedResults.Created($"/api/v1/appointments/{created.Id}", created);
    }
}

/// <summary>
/// Proposes an appointment and stores it through the unit of work, like every other change. A proposal maps to no
/// integration event (<see cref="IntegrationEventMapper"/>), so nothing is published yet.
/// </summary>
/// <param name="db">The context.</param>
/// <param name="events">The outbox publisher.</param>
/// <param name="unitOfWork">Commits the appointment and the outbox.</param>
/// <param name="metrics">The context's metrics.</param>
/// <param name="clock">The clock, at the database's precision.</param>
internal sealed class CreateAppointmentHandler(
    CoordinationDbContext db,
    IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork,
    CoordinationMetrics metrics,
    TimeProvider clock)
{
    public async Task<Result<AppointmentResponse>> HandleAsync(CreateAppointmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var activity = CoordinationTelemetry.ActivitySource.StartActivity("CreateAppointment");
        activity?.SetTag(CoordinationTelemetry.CaseIdAttribute, request.CaseId);

        var now = clock.GetUtcNow();
        var proposed = Appointment.Propose(
            request.CaseId.GetValueOrDefault(),
            request.Type.GetValueOrDefault(),
            // Stored with PostgreSQL's microsecond precision: the response and the next read agree.
            DatabasePrecisionTimeProvider.Truncate(request.ScheduledAt.GetValueOrDefault().ToUniversalTime()),
            request.DurationMinutes,
            request.Location,
            request.MilestoneId,
            now);
        if (proposed.Value is not Appointment appointment)
        {
            return proposed.Error!;
        }

        activity?.SetTag(CoordinationTelemetry.AppointmentIdAttribute, appointment.Id);
        db.Appointments.Add(appointment);
        await events.PublishAllAsync(IntegrationEventMapper.Map(appointment, appointment.DequeueDomainEvents()), cancellationToken);
        await unitOfWork.CommitAsync(cancellationToken);

        metrics.Created(appointment);
        return AppointmentResponse.From(appointment, db.VersionOf(appointment), now);
    }
}
