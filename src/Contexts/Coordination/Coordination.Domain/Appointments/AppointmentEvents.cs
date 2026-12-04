using Coordination.Domain.Common;

namespace Coordination.Domain.Appointments;

/// <summary>A coordinator proposed an appointment. It publishes nothing: the appointment is a draft until it is booked.</summary>
/// <param name="AppointmentId">The appointment.</param>
/// <param name="OccurredAt">When it was created.</param>
public sealed record AppointmentProposed(Guid AppointmentId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>
/// An appointment's status changed; a change to Booked also publishes <c>appointment-booked</c>, a change to Completed
/// <c>appointment-completed</c>.
/// </summary>
/// <param name="AppointmentId">The appointment.</param>
/// <param name="From">The status before.</param>
/// <param name="To">The status after.</param>
/// <param name="OccurredAt">When it changed.</param>
public sealed record AppointmentStatusChanged(Guid AppointmentId, AppointmentStatus From, AppointmentStatus To, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>
/// An appointment was found missed, once per appointment: a coordinator marked it a no-show, or the missed-appointment check
/// found it still Booked after its grace period. Publishes <c>appointment-missed</c>.
/// </summary>
/// <param name="AppointmentId">The appointment.</param>
/// <param name="Reason">Why it counts as missed.</param>
/// <param name="OccurredAt">When it was found missed.</param>
public sealed record AppointmentMissed(Guid AppointmentId, MissedReason Reason, DateTimeOffset OccurredAt) : IDomainEvent;
