namespace Coordination.Api.Features.DetectMissedAppointments;

/// <summary>
/// The command that reports a booked appointment missed if nobody completed, canceled or marked it by its start plus the
/// grace period. It never leaves the process: booking schedules it on the durable local queue
/// <see cref="MissedAppointmentQueue.Name"/> for <paramref name="MissedAfter"/>, in the same transaction as the booking,
/// and <see cref="DetectMissedAppointmentHandler"/> handles it then.
/// </summary>
/// <remarks>
/// It carries the appointment id and the instant it was scheduled for only, so the message stored in the inbox table is
/// PHI-free. The instant lets the check tell its own booking from another (<c>StaleMissCheck</c>). Public, because
/// Wolverine compiles the code that calls its handler into another assembly.
/// </remarks>
/// <param name="AppointmentId">The appointment.</param>
/// <param name="MissedAfter">The appointment's <c>missedAfter</c> when the check was scheduled.</param>
public sealed record DetectMissedAppointment(Guid AppointmentId, DateTimeOffset MissedAfter);
