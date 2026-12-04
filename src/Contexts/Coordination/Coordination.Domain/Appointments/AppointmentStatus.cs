namespace Coordination.Domain.Appointments;

/// <summary>
/// Where an <see cref="Appointment"/> stands: Proposed → Booked → Completed, Canceled or NoShow
/// (<see cref="Appointment.TargetStatus"/> is the state machine). Completed, Canceled and NoShow are terminal.
/// </summary>
public enum AppointmentStatus
{
    /// <summary>Suggested for a time, not confirmed with the patient or the provider yet.</summary>
    Proposed,

    /// <summary>Confirmed for its time. The missed-appointment check is scheduled from now on.</summary>
    Booked,

    /// <summary>Took place. Terminal; publishes <c>appointment-completed</c>, which may complete a care-plan milestone.</summary>
    Completed,

    /// <summary>Called off before it took place. Terminal.</summary>
    Canceled,

    /// <summary>The patient did not attend, as a coordinator recorded. Terminal.</summary>
    NoShow,
}

/// <summary>The commands that change an <see cref="Appointment"/>'s status, one per lifecycle method.</summary>
public enum AppointmentAction
{
    /// <summary><see cref="Appointment.Book"/>: Proposed to Booked, while the start is still ahead.</summary>
    Book,

    /// <summary><see cref="Appointment.Complete"/>: Booked to Completed.</summary>
    Complete,

    /// <summary><see cref="Appointment.Cancel"/>: Proposed or Booked to Canceled.</summary>
    Cancel,

    /// <summary><see cref="Appointment.MarkNoShow"/>: Booked to NoShow.</summary>
    MarkNoShow,
}

/// <summary>
/// The kind of an appointment: the v0.6 values, the same as the contract's <c>AppointmentType</c>, which the API maps it
/// to. A copy, so that the domain never references a Contracts project.
/// </summary>
public enum AppointmentType
{
    /// <summary>A follow-up visit.</summary>
    FollowUp,

    /// <summary>Lab work.</summary>
    LabWork,

    /// <summary>A specialist visit.</summary>
    Specialist,
}

/// <summary>Why an appointment counts as missed (<see cref="Appointment.MissedReason"/>).</summary>
public enum MissedReason
{
    /// <summary>A coordinator marked it a no-show (<see cref="Appointment.MarkNoShow"/>).</summary>
    NoShow,

    /// <summary>
    /// The missed-appointment check found it still Booked, with no completion recorded, its grace period after the start
    /// (<see cref="Appointment.DetectMissed"/>).
    /// </summary>
    NotCompleted,
}

/// <summary>
/// The documented code set of <see cref="MissedReason"/> on the wire (<c>reasonCode</c> of <c>appointment-missed</c>): a
/// string code rather than an enum, so a new reason is an additive change of the code set and not a breaking change of
/// the contract (docs/architecture/event-contract-policy.md, section 3).
/// </summary>
public static class MissedReasonCodes
{
    /// <summary>The code of <see cref="MissedReason.NoShow"/>.</summary>
    public const string NoShow = "no-show";

    /// <summary>The code of <see cref="MissedReason.NotCompleted"/>.</summary>
    public const string NotCompleted = "not-completed";

    /// <summary>Returns the code of a reason.</summary>
    /// <param name="reason">The reason.</param>
    /// <returns>The code.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The reason is not defined.</exception>
    public static string CodeOf(MissedReason reason) => reason switch
    {
        MissedReason.NoShow => NoShow,
        MissedReason.NotCompleted => NotCompleted,
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "Not a missed reason."),
    };
}
