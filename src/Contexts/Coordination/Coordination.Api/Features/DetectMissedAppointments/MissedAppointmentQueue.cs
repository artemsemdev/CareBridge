using Coordination.Api.Infrastructure.Persistence;
using Coordination.Domain.Appointments;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace Coordination.Api.Features.DetectMissedAppointments;

/// <summary>
/// The durable local queue that runs the scheduled missed-appointment checks (<see cref="DetectMissedAppointment"/>).
/// Booking stages the check through the same EF Core outbox as the appointment's events, scheduled for the appointment's
/// <c>missedAfter</c>, so both commit in one transaction: the envelope waits in <c>wolverine.wolverine_incoming_envelopes</c>
/// with the status <c>Scheduled</c>, survives a restart, and the durability agent of any replica runs it when it is due.
/// No broker is involved.
/// </summary>
/// <remarks>
/// The only Wolverine type the appointment commands depend on: the command runner calls <see cref="ScheduleAsync"/>, not
/// the messaging library.
/// </remarks>
/// <param name="outbox">Wolverine's outbox for the request's <see cref="CoordinationDbContext"/>, shared with the unit of work.</param>
internal sealed class MissedAppointmentQueue(IDbContextOutbox<CoordinationDbContext> outbox)
{
    /// <summary>The name of the durable local queue.</summary>
    public const string Name = "appointment-missed-check";

    /// <summary>Routes <see cref="DetectMissedAppointment"/> to the durable local queue.</summary>
    /// <param name="wolverine">The Wolverine options.</param>
    public static void Configure(WolverineOptions wolverine)
    {
        ArgumentNullException.ThrowIfNull(wolverine);

        wolverine.PublishMessage<DetectMissedAppointment>().ToLocalQueue(Name);
        wolverine.LocalQueue(Name).UseDurableInbox();
    }

    /// <summary>
    /// Stages the missed-appointment check of a booked appointment in the current unit of work, scheduled for its
    /// <see cref="Appointment.MissedAfter"/>; it is stored when the unit of work commits.
    /// </summary>
    /// <param name="appointment">The appointment, just booked.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the check is staged.</returns>
    /// <exception cref="InvalidOperationException">The appointment was never booked.</exception>
    public ValueTask ScheduleAsync(Appointment appointment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(appointment);
        cancellationToken.ThrowIfCancellationRequested();

        var missedAfter = appointment.MissedAfter
            ?? throw new InvalidOperationException($"Appointment {appointment.Id} is not booked; it has no missed-appointment check.");
        return outbox.ScheduleAsync(new DetectMissedAppointment(appointment.Id, missedAfter), missedAfter);
    }
}
