using Coordination.Domain.Common;

namespace Coordination.Domain.Appointments;

/// <summary>
/// A patient's appointment for a case (PRD FR-6): a follow-up visit, lab work or a specialist visit at a time, optionally
/// the appointment a care-plan milestone asks for. Coordinators propose it, book it once the time is confirmed, and record
/// whether it took place.
/// </summary>
/// <remarks>
/// <para>
/// <b>Lifecycle</b> (<see cref="TargetStatus"/>, the v0.6 state machine): Proposed → Booked (<see cref="Book"/>); Booked →
/// Completed (<see cref="Complete"/>) or NoShow (<see cref="MarkNoShow"/>); Proposed or Booked → Canceled
/// (<see cref="Cancel"/>). Completed, Canceled and NoShow are terminal. Any other move returns
/// <see cref="DomainError.InvalidTransition"/> and changes nothing.
/// </para>
/// <para>
/// <b>Missed appointments.</b> Booking fixes <see cref="MissedAfter"/>, the start plus the grace period of
/// <see cref="MissedAppointmentPolicy"/>. An appointment is missed at most once (<see cref="MissedAt"/>,
/// <see cref="MissedReason"/>, <see cref="AppointmentMissed"/>): when a coordinator marks it a no-show, or when the
/// missed-appointment check (<see cref="DetectMissed"/>) finds it still Booked after <see cref="MissedAfter"/>. The check
/// does not mark it NoShow: only a coordinator knows the patient did not attend, and a visit that took place but was not
/// recorded in time can still be completed (and complete its milestone). The appointment is <see cref="IsOverdue"/> from
/// <see cref="MissedAfter"/> until it is closed.
/// </para>
/// <para>
/// <b>PHI.</b> <see cref="Location"/> is free text (a clinic, a room, a provider's practice), so it never leaves the
/// context in an event. There are no clinical notes.
/// </para>
/// </remarks>
public sealed class Appointment : AggregateRoot
{
    /// <summary>The longest location.</summary>
    public const int MaxLocationLength = 200;

    /// <summary>The shortest appointment, in minutes.</summary>
    public const int MinDurationMinutes = 5;

    /// <summary>The longest appointment, in minutes: a working day.</summary>
    public const int MaxDurationMinutes = 480;

    /// <summary>The duration when none is given, in minutes.</summary>
    public const int DefaultDurationMinutes = 30;

    private const string EntityName = "Appointment";

    /// <summary>The furthest ahead an appointment may be scheduled.</summary>
    public static readonly TimeSpan MaxScheduledAhead = TimeSpan.FromDays(365);

    private Appointment(
        Guid id,
        Guid caseId,
        AppointmentType type,
        DateTimeOffset scheduledAt,
        int durationMinutes,
        string location,
        Guid? milestoneId,
        DateTimeOffset proposedAt)
        : base(id)
    {
        CaseId = caseId;
        Type = type;
        ScheduledAt = scheduledAt;
        DurationMinutes = durationMinutes;
        Location = location;
        MilestoneId = milestoneId;
        ProposedAt = proposedAt;
        Status = AppointmentStatus.Proposed;
    }

#pragma warning disable CS8618 // The object-relational mapper sets every property when it materializes an appointment.
    private Appointment()
    {
    }
#pragma warning restore CS8618

    /// <summary>Gets the case the appointment belongs to.</summary>
    public Guid CaseId { get; }

    /// <summary>Gets what kind of appointment it is.</summary>
    public AppointmentType Type { get; }

    /// <summary>Gets when the appointment starts.</summary>
    public DateTimeOffset ScheduledAt { get; }

    /// <summary>Gets how long it takes, in minutes.</summary>
    public int DurationMinutes { get; }

    /// <summary>Gets where it takes place; may be empty. Free text, so it never leaves the context in an event.</summary>
    public string Location { get; }

    /// <summary>Gets the care-plan milestone the appointment fulfils: completing it completes the milestone.</summary>
    public Guid? MilestoneId { get; }

    /// <summary>Gets where the appointment stands.</summary>
    public AppointmentStatus Status { get; private set; }

    /// <summary>Gets when the appointment was proposed: created.</summary>
    public DateTimeOffset ProposedAt { get; }

    /// <summary>Gets when it was booked.</summary>
    public DateTimeOffset? BookedAt { get; private set; }

    /// <summary>Gets the subject of the user who booked it.</summary>
    public string? BookedBy { get; private set; }

    /// <summary>Gets when the appointment counts as missed if nobody completed it: its start plus the grace period at booking.</summary>
    public DateTimeOffset? MissedAfter { get; private set; }

    /// <summary>Gets when it was found missed: marked a no-show, or reported by the missed-appointment check.</summary>
    public DateTimeOffset? MissedAt { get; private set; }

    /// <summary>Gets why it counts as missed.</summary>
    public MissedReason? MissedReason { get; private set; }

    /// <summary>Gets when it was completed.</summary>
    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>Gets the subject of the user who completed it.</summary>
    public string? CompletedBy { get; private set; }

    /// <summary>Gets when it was canceled.</summary>
    public DateTimeOffset? CanceledAt { get; private set; }

    /// <summary>Gets the subject of the user who canceled it.</summary>
    public string? CanceledBy { get; private set; }

    /// <summary>Gets when it was marked a no-show.</summary>
    public DateTimeOffset? NoShowAt { get; private set; }

    /// <summary>Gets the subject of the user who marked it a no-show.</summary>
    public string? NoShowBy { get; private set; }

    /// <summary>Gets a value indicating whether the appointment is Completed, Canceled or NoShow and can no longer change.</summary>
    public bool IsClosed => Status is AppointmentStatus.Completed or AppointmentStatus.Canceled or AppointmentStatus.NoShow;

    /// <summary>
    /// Gets the status an action leads to from a status, or <see langword="null"/> when the action is not allowed there.
    /// This is the appointment state machine, the v0.6 one.
    /// </summary>
    /// <param name="from">The current status.</param>
    /// <param name="action">The action.</param>
    /// <returns>The target status, or <see langword="null"/>.</returns>
    public static AppointmentStatus? TargetStatus(AppointmentStatus from, AppointmentAction action) => (from, action) switch
    {
        (AppointmentStatus.Proposed, AppointmentAction.Book) => AppointmentStatus.Booked,
        (AppointmentStatus.Booked, AppointmentAction.Complete) => AppointmentStatus.Completed,
        (AppointmentStatus.Booked, AppointmentAction.MarkNoShow) => AppointmentStatus.NoShow,
        (AppointmentStatus.Proposed or AppointmentStatus.Booked, AppointmentAction.Cancel) => AppointmentStatus.Canceled,
        _ => null,
    };

    /// <summary>
    /// Proposes an appointment for a case and records <see cref="AppointmentProposed"/>. It is booked once the time is
    /// confirmed.
    /// </summary>
    /// <param name="caseId">The case. Never <see cref="Guid.Empty"/>.</param>
    /// <param name="type">What kind of appointment it is.</param>
    /// <param name="scheduledAt">When it starts: after <paramref name="now"/> and at most <see cref="MaxScheduledAhead"/> ahead.</param>
    /// <param name="durationMinutes">How long it takes: <see cref="MinDurationMinutes"/> to <see cref="MaxDurationMinutes"/>; <see langword="null"/> for <see cref="DefaultDurationMinutes"/>.</param>
    /// <param name="location">Where: at most <see cref="MaxLocationLength"/> characters after trimming; may be empty.</param>
    /// <param name="milestoneId">The care-plan milestone it fulfils, if any. Never <see cref="Guid.Empty"/>.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The appointment, or <see cref="DomainError.ValidationFailed"/> on the first invalid input.</returns>
    public static Result<Appointment> Propose(
        Guid caseId,
        AppointmentType type,
        DateTimeOffset scheduledAt,
        int? durationMinutes,
        string? location,
        Guid? milestoneId,
        DateTimeOffset now)
    {
        if (caseId == Guid.Empty)
        {
            return new DomainError.ValidationFailed("caseId", "A case id is required.");
        }

        if (!Enum.IsDefined(type))
        {
            return new DomainError.ValidationFailed("type", "The type is not a known appointment type.");
        }

        if (ValidateScheduledAt(scheduledAt, now) is { } scheduleError)
        {
            return scheduleError;
        }

        if (ValidateDuration(durationMinutes) is { } durationError)
        {
            return durationError;
        }

        if (ValidateLocation(location) is { } locationError)
        {
            return locationError;
        }

        if (milestoneId == Guid.Empty)
        {
            return new DomainError.ValidationFailed("milestoneId", "The milestone id must not be the empty GUID.");
        }

        var appointment = new Appointment(
            Guid.CreateVersion7(now),
            caseId,
            type,
            scheduledAt,
            durationMinutes ?? DefaultDurationMinutes,
            location?.Trim() ?? string.Empty,
            milestoneId,
            now);
        appointment.Raise(new AppointmentProposed(appointment.Id, now));
        return appointment;
    }

    /// <summary>Checks a start time: after <paramref name="now"/> and at most <see cref="MaxScheduledAhead"/> ahead.</summary>
    /// <param name="scheduledAt">The start.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The error, or <see langword="null"/> when it is valid.</returns>
    public static DomainError.ValidationFailed? ValidateScheduledAt(DateTimeOffset scheduledAt, DateTimeOffset now) => scheduledAt switch
    {
        _ when scheduledAt <= now => new DomainError.ValidationFailed("scheduledAt", "The appointment must start in the future."),
        _ when scheduledAt > now + MaxScheduledAhead => new DomainError.ValidationFailed("scheduledAt", $"The appointment must start at most {MaxScheduledAhead.Days} days ahead."),
        _ => null,
    };

    /// <summary>Checks a duration.</summary>
    /// <param name="durationMinutes">The duration in minutes, or <see langword="null"/> for the default.</param>
    /// <returns>The error, or <see langword="null"/> when it is valid.</returns>
    public static DomainError.ValidationFailed? ValidateDuration(int? durationMinutes) =>
        durationMinutes is { } minutes && (minutes < MinDurationMinutes || minutes > MaxDurationMinutes)
            ? new DomainError.ValidationFailed("durationMinutes", $"The duration must be {MinDurationMinutes} to {MaxDurationMinutes} minutes.")
            : null;

    /// <summary>Checks a location.</summary>
    /// <param name="location">The location.</param>
    /// <returns>The error, or <see langword="null"/> when it is valid.</returns>
    public static DomainError.ValidationFailed? ValidateLocation(string? location) =>
        (location?.Trim().Length ?? 0) > MaxLocationLength
            ? new DomainError.ValidationFailed("location", $"A location must be at most {MaxLocationLength} characters.")
            : null;

    /// <summary>Returns whether the appointment is overdue: Booked and past <see cref="MissedAfter"/>.</summary>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> when it is overdue.</returns>
    public bool IsOverdue(DateTimeOffset now) => Status == AppointmentStatus.Booked && MissedAfter is { } after && after <= now;

    /// <summary>
    /// Books the appointment: Proposed → Booked, recording who and when, and fixes <see cref="MissedAfter"/> from the
    /// policy. An appointment whose start has passed cannot be booked (<see cref="DomainError.RuleViolated"/>, rule
    /// <c>appointment.start-in-the-past</c>): propose it again for a new time.
    /// </summary>
    /// <param name="actor">The subject of the user who books it, from the validated token.</param>
    /// <param name="policy">When a booked appointment counts as missed.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or why it was refused.</returns>
    public Result<Transition<AppointmentStatus>> Book(string actor, MissedAppointmentPolicy policy, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        ArgumentNullException.ThrowIfNull(policy);

        if (TargetStatus(Status, AppointmentAction.Book) is not { } target)
        {
            return Refused(AppointmentAction.Book);
        }

        if (ScheduledAt <= now)
        {
            return new DomainError.RuleViolated(
                "appointment.start-in-the-past",
                $"Appointment {Id} started already and cannot be booked. Propose a new appointment for a future time.");
        }

        BookedAt = now;
        BookedBy = actor;
        MissedAfter = policy.MissedAfter(ScheduledAt);
        return Move(target, now);
    }

    /// <summary>
    /// Completes the appointment: Booked → Completed, recording who and when. Allowed after it was reported missed (a visit
    /// that took place but was recorded late). Its <see cref="AppointmentStatusChanged"/> publishes
    /// <c>appointment-completed</c> with the milestone id.
    /// </summary>
    /// <param name="actor">The subject of the user who completes it.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/>.</returns>
    public Result<Transition<AppointmentStatus>> Complete(string actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        if (TargetStatus(Status, AppointmentAction.Complete) is not { } target)
        {
            return Refused(AppointmentAction.Complete);
        }

        CompletedAt = now;
        CompletedBy = actor;
        return Move(target, now);
    }

    /// <summary>Cancels the appointment: Proposed or Booked → Canceled, recording who and when.</summary>
    /// <param name="actor">The subject of the user who cancels it.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/>.</returns>
    public Result<Transition<AppointmentStatus>> Cancel(string actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        if (TargetStatus(Status, AppointmentAction.Cancel) is not { } target)
        {
            return Refused(AppointmentAction.Cancel);
        }

        CanceledAt = now;
        CanceledBy = actor;
        return Move(target, now);
    }

    /// <summary>
    /// Marks the appointment a no-show: Booked → NoShow, recording who and when. Unless the missed-appointment check reported
    /// it already, it is now missed (<see cref="MissedReason.NoShow"/>, <see cref="AppointmentMissed"/>).
    /// </summary>
    /// <param name="actor">The subject of the user who marks it.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/>.</returns>
    public Result<Transition<AppointmentStatus>> MarkNoShow(string actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        if (TargetStatus(Status, AppointmentAction.MarkNoShow) is not { } target)
        {
            return Refused(AppointmentAction.MarkNoShow);
        }

        NoShowAt = now;
        NoShowBy = actor;
        var transition = Move(target, now);
        if (MissedAt is null)
        {
            RecordMissed(Appointments.MissedReason.NoShow, now);
        }

        return transition;
    }

    /// <summary>Applies a lifecycle action: the entry point of the API's command runner.</summary>
    /// <param name="action">The action.</param>
    /// <param name="actor">The subject of the user who acts.</param>
    /// <param name="policy">When a booked appointment counts as missed, for <see cref="AppointmentAction.Book"/>.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or why it was refused.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The action is not defined.</exception>
    public Result<Transition<AppointmentStatus>> Apply(AppointmentAction action, string actor, MissedAppointmentPolicy policy, DateTimeOffset now) => action switch
    {
        AppointmentAction.Book => Book(actor, policy, now),
        AppointmentAction.Complete => Complete(actor, now),
        AppointmentAction.Cancel => Cancel(actor, now),
        AppointmentAction.MarkNoShow => MarkNoShow(actor, now),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Not an appointment action."),
    };

    /// <summary>
    /// The missed-appointment check, which booking schedules for <see cref="MissedAfter"/>: a Booked appointment that
    /// nobody completed, canceled or marked by then is reported missed (<see cref="MissedReason.NotCompleted"/>,
    /// <see cref="AppointmentMissed"/>). Its status stays Booked. Idempotent: an appointment missed before answers
    /// <see cref="AlreadyMissed"/>, a closed one <see cref="DomainError.InvalidTransition"/>, a check scheduled for another
    /// booking time <see cref="StaleMissCheck"/>, and a check that runs early <see cref="MissNotDue"/>; none of them changes
    /// anything.
    /// </summary>
    /// <param name="missedAfter">The instant the check was scheduled for.</param>
    /// <param name="now">The current time.</param>
    /// <returns>What happened (<see cref="DetectMissResult"/>).</returns>
    public DetectMissResult DetectMissed(DateTimeOffset missedAfter, DateTimeOffset now)
    {
        if (MissedAt is { } missedAt && MissedReason is { } reason)
        {
            return new AlreadyMissed(missedAt, reason);
        }

        if (Status != AppointmentStatus.Booked)
        {
            return new DomainError.InvalidTransition(EntityName, Id, Status.ToString(), "DetectMissed");
        }

        if (MissedAfter != missedAfter)
        {
            return new StaleMissCheck(MissedAfter);
        }

        if (now < missedAfter)
        {
            return new MissNotDue(missedAfter);
        }

        RecordMissed(Appointments.MissedReason.NotCompleted, now);
        return new MissRecorded(now);
    }

    private void RecordMissed(MissedReason reason, DateTimeOffset now)
    {
        MissedAt = now;
        MissedReason = reason;
        Raise(new AppointmentMissed(Id, reason, now));
    }

    private Transition<AppointmentStatus> Move(AppointmentStatus target, DateTimeOffset now)
    {
        var from = Status;
        Status = target;
        Raise(new AppointmentStatusChanged(Id, from, target, now));
        return new Transition<AppointmentStatus>(from, target);
    }

    private DomainError.InvalidTransition Refused(AppointmentAction action) =>
        new(EntityName, Id, Status.ToString(), action.ToString());
}
