using CareBridge.BuildingBlocks.Messaging;
using Coordination.Api.Features.Shared;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Api.Infrastructure.Telemetry;
using Coordination.Domain.Appointments;
using Coordination.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Coordination.Api.Features.DetectMissedAppointments;

/// <summary>
/// Runs one missed-appointment check at an explicit instant: loads the appointment, asks the aggregate
/// (<see cref="Appointment.DetectMissed"/>), and saves the miss with its <c>appointment-missed</c> event in one transaction
/// through the outbox. <see cref="DetectMissedAppointmentHandler"/> runs it with the host's clock when the scheduled
/// <see cref="DetectMissedAppointment"/> is due; the tests run it with a fake one.
/// </summary>
/// <remarks>
/// <para>
/// <b>Idempotent.</b> An appointment that was completed, canceled or marked a no-show in the meantime, was reported missed
/// before, or no longer has the booking the check was scheduled for, is left as it is and nothing is published, so a
/// redelivered, late or stale message does no harm. An appointment that no longer exists is logged and dropped.
/// </para>
/// <para>
/// <b>Concurrency.</b> The appointment is saved under its <c>xmin</c>. If a coordinator completes it between the load and the
/// save, the save throws <see cref="DbUpdateConcurrencyException"/> and nothing is saved; the messaging error policy
/// retries the message, and the retry finds the appointment completed.
/// </para>
/// </remarks>
/// <param name="db">The context.</param>
/// <param name="events">The outbox publisher.</param>
/// <param name="unitOfWork">Commits the appointment and the outbox.</param>
/// <param name="metrics">The context's metrics.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class MissedAppointmentDetector(
    CoordinationDbContext db,
    IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork,
    CoordinationMetrics metrics,
    ILogger<MissedAppointmentDetector> logger)
{
    /// <summary>Reports the appointment missed if it still is.</summary>
    /// <param name="appointmentId">The appointment.</param>
    /// <param name="missedAfter">The instant the check was scheduled for.</param>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>What happened.</returns>
    public async Task<MissCheckOutcome> DetectAsync(Guid appointmentId, DateTimeOffset missedAfter, DateTimeOffset now, CancellationToken cancellationToken)
    {
        using var activity = CoordinationTelemetry.ActivitySource.StartActivity("DetectMissedAppointment");
        activity?.SetTag(CoordinationTelemetry.AppointmentIdAttribute, appointmentId);

        var appointment = await db.Appointments.SingleOrDefaultAsync(candidate => candidate.Id == appointmentId, cancellationToken);
        if (appointment is null)
        {
            LogUnknownAppointment(appointmentId);
            return MissCheckOutcome.Unchanged;
        }

        activity?.SetTag(CoordinationTelemetry.CaseIdAttribute, appointment.CaseId);
        switch (appointment.DetectMissed(missedAfter, now))
        {
            case MissRecorded:
                await events.PublishAllAsync(IntegrationEventMapper.Map(appointment, appointment.DequeueDomainEvents()), cancellationToken);
                await unitOfWork.CommitAsync(cancellationToken);
                metrics.Missed(MissedReason.NotCompleted);
                LogMissed(appointmentId, appointment.CaseId);
                return MissCheckOutcome.Missed;

            case MissNotDue notDue:
                return MissCheckOutcome.NotDue(notDue.MissedAfter);

            case AlreadyMissed:
                return MissCheckOutcome.Unchanged;

            case StaleMissCheck:
                LogStale(appointmentId);
                return MissCheckOutcome.Unchanged;

            case DomainError:
                // Completed, canceled or marked a no-show in time: nothing is missed.
                return MissCheckOutcome.Unchanged;
        }

        throw new System.Diagnostics.UnreachableException("DetectMissResult has five cases.");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Appointment {AppointmentId} is due for its missed-appointment check but does not exist; the check is dropped.")]
    private partial void LogUnknownAppointment(Guid appointmentId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Appointment {AppointmentId} of case {CaseId} was not completed within its grace period and is reported missed.")]
    private partial void LogMissed(Guid appointmentId, Guid caseId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "The missed-appointment check of appointment {AppointmentId} belongs to another booking; it is dropped.")]
    private partial void LogStale(Guid appointmentId);
}

/// <summary>What <see cref="MissedAppointmentDetector.DetectAsync"/> did.</summary>
/// <param name="Kind">The outcome.</param>
/// <param name="MissedAfter">When the appointment counts as missed, for <see cref="MissCheckOutcomeKind.NotDue"/>.</param>
internal sealed record MissCheckOutcome(MissCheckOutcomeKind Kind, DateTimeOffset? MissedAfter = null)
{
    /// <summary>The appointment was reported missed and <c>appointment-missed</c> published.</summary>
    public static readonly MissCheckOutcome Missed = new(MissCheckOutcomeKind.Missed);

    /// <summary>Nothing to do: closed, missed before, a stale check, or gone.</summary>
    public static readonly MissCheckOutcome Unchanged = new(MissCheckOutcomeKind.Unchanged);

    /// <summary>The grace period has not passed yet.</summary>
    /// <param name="missedAfter">When it does.</param>
    /// <returns>The outcome.</returns>
    public static MissCheckOutcome NotDue(DateTimeOffset missedAfter) => new(MissCheckOutcomeKind.NotDue, missedAfter);
}

/// <summary>The kinds of <see cref="MissCheckOutcome"/>.</summary>
internal enum MissCheckOutcomeKind
{
    /// <summary>Reported missed.</summary>
    Missed,

    /// <summary>Nothing to do.</summary>
    Unchanged,

    /// <summary>Not due yet.</summary>
    NotDue,
}
