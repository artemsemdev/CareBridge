using CareManagement.Domain.Common;

namespace CareManagement.Domain.CarePlans;

/// <summary>
/// A follow-up step of a care plan with a due date. An entity inside the <see cref="CarePlan"/> aggregate: it has an
/// identity, but only the plan changes it, so the plan can enforce that milestones move only while it is active and
/// complete itself when the last one is done.
/// </summary>
/// <remarks>
/// State machine (context README): Pending → Due (the due date is reached), Pending/Due → Completed, Pending/Due →
/// Skipped (with a reason), Due → Missed, and Missed → Completed as a late completion: only a coordination task or
/// appointment that did the follow-up completes a missed milestone (#79). Completed and Skipped are final. Missed is
/// resolved, like them (it counts as terminal for the plan's completion), but a late completion can still move it on.
/// </remarks>
public sealed class Milestone
{
    internal const string EntityName = nameof(Milestone);

    internal Milestone(Guid id, MilestoneDefinition definition)
    {
        Id = id;
        Code = definition.Code;
        Title = definition.Title;
        Kind = definition.Kind;
        DueDate = definition.DueDate;
        Status = MilestoneStatus.Pending;
    }

#pragma warning disable CS8618 // The object-relational mapper sets every property when it materializes a milestone (#63).
    private Milestone()
    {
    }
#pragma warning restore CS8618

    /// <summary>Gets the identity of the milestone, unique across care plans.</summary>
    public Guid Id { get; }

    /// <summary>Gets the milestone code from the template.</summary>
    public string Code { get; }

    /// <summary>Gets the display title from the template.</summary>
    public string Title { get; }

    /// <summary>Gets what kind of follow-up the milestone asks for.</summary>
    public MilestoneKind Kind { get; }

    /// <summary>Gets the date the milestone falls due.</summary>
    public DateOnly DueDate { get; }

    /// <summary>Gets the current status.</summary>
    public MilestoneStatus Status { get; private set; }

    /// <summary>Gets when the milestone became due; <see langword="null"/> while it is pending.</summary>
    public DateTimeOffset? BecameDueAt { get; private set; }

    /// <summary>Gets when the milestone reached a terminal status; for a late completion, when it was completed.</summary>
    public DateTimeOffset? ResolvedAt { get; private set; }

    /// <summary>Gets what completed the milestone; <see langword="null"/> unless it is Completed.</summary>
    public MilestoneSource? CompletedBy { get; private set; }

    /// <summary>Gets why the milestone was skipped; <see langword="null"/> unless it is Skipped.</summary>
    public Reason? SkipReason { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the milestone is resolved: Completed, Missed or Skipped. A resolved milestone counts
    /// toward the plan's completion and no longer changes, except that a late completion moves a Missed one to Completed.
    /// </summary>
    public bool IsTerminal => IsTerminalStatus(Status);

    /// <summary>Gets a value indicating whether a status is terminal (resolved): Completed, Missed or Skipped.</summary>
    /// <param name="status">The status.</param>
    /// <returns><see langword="true"/> for a terminal status.</returns>
    public static bool IsTerminalStatus(MilestoneStatus status) =>
        status is MilestoneStatus.Completed or MilestoneStatus.Missed or MilestoneStatus.Skipped;

    /// <summary>Pending → Due, once the calendar date of <paramref name="now"/> has reached the due date.</summary>
    internal Result<Transition<MilestoneStatus>> MarkDue(DateTimeOffset now)
    {
        if (Status != MilestoneStatus.Pending)
        {
            return InvalidTransition("MarkDue");
        }

        if (DateOnly.FromDateTime(now.DateTime) < DueDate)
        {
            return new DomainError.RuleViolated(
                "milestone.not-yet-due",
                "A milestone becomes due on its due date, not before.");
        }

        BecameDueAt = now;
        return MoveTo(MilestoneStatus.Due);
    }

    /// <summary>
    /// Gets a value indicating whether completing the milestone from <paramref name="source"/> is a late completion: the
    /// milestone was missed, and a coordination task or appointment (never a coordinator directly) did the follow-up.
    /// </summary>
    /// <param name="source">What completes the milestone.</param>
    /// <returns><see langword="true"/> for a late completion.</returns>
    internal bool IsLateCompletionBy(MilestoneSource source) =>
        Status == MilestoneStatus.Missed && source.Kind != MilestoneSourceKind.Manual;

    /// <summary>
    /// Pending/Due → Completed, or Missed → Completed for a late completion (<see cref="IsLateCompletionBy"/>). The
    /// caller has already handled an already completed milestone.
    /// </summary>
    internal Result<Transition<MilestoneStatus>> Complete(MilestoneSource source, DateTimeOffset now)
    {
        if (Status is not (MilestoneStatus.Pending or MilestoneStatus.Due) && !IsLateCompletionBy(source))
        {
            return InvalidTransition("Complete");
        }

        CompletedBy = source;
        ResolvedAt = now;
        return MoveTo(MilestoneStatus.Completed);
    }

    /// <summary>Pending/Due → Skipped, with a reason.</summary>
    internal Result<Transition<MilestoneStatus>> Skip(Reason reason, DateTimeOffset now)
    {
        if (Status is not (MilestoneStatus.Pending or MilestoneStatus.Due))
        {
            return InvalidTransition("Skip");
        }

        SkipReason = reason;
        ResolvedAt = now;
        return MoveTo(MilestoneStatus.Skipped);
    }

    /// <summary>Due → Missed.</summary>
    internal Result<Transition<MilestoneStatus>> MarkMissed(DateTimeOffset now)
    {
        if (Status != MilestoneStatus.Due)
        {
            return InvalidTransition("MarkMissed");
        }

        ResolvedAt = now;
        return MoveTo(MilestoneStatus.Missed);
    }

    private Transition<MilestoneStatus> MoveTo(MilestoneStatus target)
    {
        var from = Status;
        Status = target;
        return new Transition<MilestoneStatus>(from, target);
    }

    private DomainError.InvalidTransition InvalidTransition(string action) =>
        new(EntityName, Id, Status.ToString(), action);
}
