using Coordination.Domain.Common;

namespace Coordination.Domain.Appointments;

/// <summary>
/// When a booked appointment that nobody completed counts as missed: its grace period after the scheduled start. Booking
/// an appointment fixes the instant (<see cref="Appointment.MissedAfter"/>), and the API schedules the missed-appointment
/// check for it (<see cref="Appointment.DetectMissed"/>).
/// </summary>
/// <remarks>
/// v0.6 showed a booked appointment as overdue as soon as its start had passed, and published <c>AppointmentMissed</c> only
/// when someone set the status to NoShow. The grace period leaves the coordinator time to record a completion after the
/// visit (an appointment takes time, and the clinic reports back later) before the appointment is reported missed. The
/// default, 4 hours, keeps the report on the same working day; the API binds it from
/// <c>Coordination:Appointments:MissedGracePeriod</c>.
/// </remarks>
/// <param name="GracePeriod">How long after the start a booked appointment may stay without a completion.</param>
public sealed record MissedAppointmentPolicy(TimeSpan GracePeriod)
{
    /// <summary>The longest grace period.</summary>
    public static readonly TimeSpan MaxGracePeriod = TimeSpan.FromDays(7);

    /// <summary>Gets the default policy: 4 hours.</summary>
    public static MissedAppointmentPolicy Default { get; } = new(TimeSpan.FromHours(4));

    /// <summary>Gets a value indicating whether the grace period is positive and at most <see cref="MaxGracePeriod"/>.</summary>
    public bool IsValid => GracePeriod > TimeSpan.Zero && GracePeriod <= MaxGracePeriod;

    /// <summary>Gets the instant after which an appointment that starts at <paramref name="scheduledAt"/> counts as missed.</summary>
    /// <param name="scheduledAt">The scheduled start.</param>
    /// <returns>The start plus the grace period.</returns>
    public DateTimeOffset MissedAfter(DateTimeOffset scheduledAt) => scheduledAt + GracePeriod;
}

/// <summary>The appointment was still Booked past its grace period and is now reported missed.</summary>
/// <param name="MissedAt">When it was found missed.</param>
public sealed record MissRecorded(DateTimeOffset MissedAt);

/// <summary>
/// The grace period has not passed yet, so nothing changed. The check fired early (a replica's clock ahead of another's) and
/// should run again at <paramref name="MissedAfter"/>.
/// </summary>
/// <param name="MissedAfter">When the appointment counts as missed.</param>
public sealed record MissNotDue(DateTimeOffset MissedAfter);

/// <summary>The appointment was found missed before (a redelivered check, or a no-show marked first): nothing changed.</summary>
/// <param name="MissedAt">When it was found missed the first time.</param>
/// <param name="Reason">Why.</param>
public sealed record AlreadyMissed(DateTimeOffset MissedAt, MissedReason Reason);

/// <summary>
/// The check was scheduled for another booking of the appointment: its <c>missedAfter</c> is not the appointment's. Nothing
/// changed; the check of the current booking decides.
/// </summary>
/// <param name="CurrentMissedAfter">The appointment's current <see cref="Appointment.MissedAfter"/>.</param>
public sealed record StaleMissCheck(DateTimeOffset? CurrentMissedAfter);

/// <summary>
/// The outcome of <see cref="Appointment.DetectMissed"/>: recorded, not due yet, already missed, a stale check, or refused
/// (<see cref="DomainError.InvalidTransition"/> once the appointment is no longer Booked: completed, canceled, or never
/// booked). A C# 15 union, so a <c>switch</c> over the five cases is exhaustive.
/// </summary>
public union DetectMissResult(MissRecorded, MissNotDue, AlreadyMissed, StaleMissCheck, DomainError);
